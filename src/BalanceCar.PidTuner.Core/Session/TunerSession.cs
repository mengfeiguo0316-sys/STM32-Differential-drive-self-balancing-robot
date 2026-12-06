using BalanceCar.PidTuner.Core.Protocol;

namespace BalanceCar.PidTuner.Core.Session;

/// <summary>
/// 协议会话：只管"把字节写成命令、把收到的字节流变成行、再匹配应答"，
/// 不碰 UI、不碰 SerialPort。串口写入通过 WriteBytes 注入，便于单元测试。
///
/// 设计要点：
///  - 同一时刻只允许一条命令在等应答（串口是半双工对话，固件应答没有序号）；
///  - 收到遥测行不打断命令等待；
///  - 超时后不再把迟到的 ok/err 当作当前命令的确认；
///  - 断线时把所有等待中的命令标记为 Disconnected，绝不重发。
/// </summary>
public sealed class TunerSession
{
    private readonly LineFramer _framer = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _sync = new();
    private PendingCommand _pending;

    /// <summary>实际写入串口的字节（用于 TX 日志）。</summary>
    public event Action<byte[]> Sent;

    /// <summary>从串口收到的原始字节块（用于 RX 日志，可能是半帧）。</summary>
    public event Action<byte[]> Received;

    /// <summary>每解析出一行就触发（含无法识别的行）。</summary>
    public event Action<ParsedLine> LineReceived;

    /// <summary>遥测样本。</summary>
    public event Action<TelemetrySample> TelemetryReceived;

    /// <summary>完整的参数回读。</summary>
    public event Action<PidParameterSet> ReportReceived;

    /// <summary>协议层提示（例如收到找不到对应命令的 ok）。</summary>
    public event Action<string> Notice;

    /// <summary>写入串口的委托；返回 false 表示没写出去。</summary>
    public Func<byte[], bool> WriteBytes { get; set; }

    /// <summary>最近一次收到字节的时间（界面用来判断链路是否还活着）。</summary>
    public DateTime LastReceiveUtc { get; private set; } = DateTime.MinValue;

    public long ReceivedByteCount { get; private set; }

    public LineFramer Framer => _framer;

    /// <summary>喂入串口收到的字节块。可以在任意线程调用。</summary>
    public void Feed(byte[] data)
    {
        if (data == null || data.Length == 0)
        {
            return;
        }

        LastReceiveUtc = DateTime.UtcNow;
        ReceivedByteCount += data.Length;
        Received?.Invoke(data);

        IReadOnlyList<string> lines = _framer.Append(data);
        foreach (string line in lines)
        {
            ParsedLine parsed = TunerLineParser.Parse(line);
            LineReceived?.Invoke(parsed);

            switch (parsed.Kind)
            {
                case ResponseKind.ParameterReport:
                    ReportReceived?.Invoke(parsed.Parameters);
                    ResolveReport(parsed.Parameters);
                    break;

                case ResponseKind.AckOk:
                    ResolveAck(true);
                    break;

                case ResponseKind.AckErr:
                    ResolveAck(false);
                    break;

                case ResponseKind.Telemetry:
                    if (parsed.Telemetry.HasValue)
                    {
                        TelemetryReceived?.Invoke(parsed.Telemetry.Value);
                    }

                    break;

                default:
                    break;
            }
        }
    }

    /// <summary>
    /// 发送一条命令并等待对应应答。同一条命令的应答必须在一个 timeout 内回来，
    /// 否则结果就是 Timeout（界面显示"已发送，未确认"）。
    /// </summary>
    public async Task<CommandResult> ExecuteAsync(
        TunerCommand command,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        if (command == null)
        {
            throw new ArgumentNullException(nameof(command));
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var completion = new TaskCompletionSource<CommandResult>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var pending = new PendingCommand(command, completion);

            lock (_sync)
            {
                _pending = pending;
            }

            Sent?.Invoke(command.Bytes);

            Func<byte[], bool> writer = WriteBytes;
            if (writer == null || !writer(command.Bytes))
            {
                lock (_sync)
                {
                    if (ReferenceEquals(_pending, pending))
                    {
                        _pending = null;
                    }
                }

                completion.TrySetResult(CommandResult.WasNotSent("串口写入失败或未打开"));
                return await completion.Task.ConfigureAwait(false);
            }

            int timeoutMs = (int)Math.Max(50, timeout.TotalMilliseconds);
            Task delay = Task.Delay(timeoutMs);

            using (cancellationToken.Register(() => completion.TrySetResult(CommandResult.WasCancelled())))
            {
                Task finished = await Task.WhenAny(completion.Task, delay).ConfigureAwait(false);
                if (ReferenceEquals(finished, completion.Task))
                {
                    return await completion.Task.ConfigureAwait(false);
                }
            }

            // 超时：撤销 pending，迟到的应答只记 Notice，不再影响任何命令。
            lock (_sync)
            {
                if (ReferenceEquals(_pending, pending))
                {
                    _pending = null;
                }
            }

            CommandResult timedOut = CommandResult.TimedOut(timeoutMs);
            completion.TrySetResult(timedOut);
            return timedOut;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>断线/重连时调用：清空半行缓存，让等待中的命令立刻以 Disconnected 结束。</summary>
    public void NotifyDisconnected()
    {
        _framer.Reset();
        PendingCommand pending;
        lock (_sync)
        {
            pending = _pending;
            _pending = null;
        }

        pending?.Completion.TrySetResult(CommandResult.WasDisconnected());
    }

    private void ResolveAck(bool ok)
    {
        PendingCommand pending;
        lock (_sync)
        {
            pending = _pending;
            if (pending == null)
            {
                Notice?.Invoke(ok
                    ? "收到 ok，但没有正在等待的命令（可能来自已超时的上一条命令），已忽略。"
                    : "收到 err，但没有正在等待的命令（可能来自已超时的上一条命令），已忽略。");
                return;
            }

            if (pending.Command.Kind == TunerCommandKind.Get)
            {
                Notice?.Invoke("收到 " + (ok ? "ok" : "err") + "，但当前等待的是 get 的整行回读，已忽略。");
                return;
            }

            _pending = null;
        }

        pending.Completion.TrySetResult(CommandResult.FromAck(ok));
    }

    private void ResolveReport(PidParameterSet report)
    {
        PendingCommand pending;
        lock (_sync)
        {
            pending = _pending;
            if (pending == null)
            {
                Notice?.Invoke("收到参数回读，但没有正在等待的 get 命令（可能是手动触发或迟到的应答）。");
                return;
            }

            if (pending.Command.Kind != TunerCommandKind.Get)
            {
                Notice?.Invoke("收到参数回读，但当前等待的不是 get 命令，已忽略。");
                return;
            }

            _pending = null;
        }

        pending.Completion.TrySetResult(CommandResult.FromReport(report));
    }

    private sealed class PendingCommand
    {
        public PendingCommand(TunerCommand command, TaskCompletionSource<CommandResult> completion)
        {
            Command = command;
            Completion = completion;
        }

        public TunerCommand Command { get; }

        public TaskCompletionSource<CommandResult> Completion { get; }
    }
}
