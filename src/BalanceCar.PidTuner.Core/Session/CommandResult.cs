using BalanceCar.PidTuner.Core.Protocol;

namespace BalanceCar.PidTuner.Core.Session;

public enum CommandOutcome
{
    /// <summary>固件回了 ok（set/default）或完整回读（get）。</summary>
    Ok,

    /// <summary>固件回了 err：整行被拒绝，没有写入任何参数。</summary>
    Err,

    /// <summary>写进串口了，但超时没有收到对应应答——只能说"已发送，未确认"。</summary>
    Timeout,

    /// <summary>命令还在等应答时连接断了。</summary>
    Disconnected,

    /// <summary>调用方取消。</summary>
    Cancelled,

    /// <summary>串口写入失败，字节没有出去。</summary>
    NotSent,
}

public sealed record CommandResult(CommandOutcome Outcome, PidParameterSet Report, string Message)
{
    public bool IsConfirmed => Outcome == CommandOutcome.Ok;

    public static CommandResult FromAck(bool ok) => ok
        ? new CommandResult(CommandOutcome.Ok, null, "已确认：固件回 ok")
        : new CommandResult(CommandOutcome.Err, null, "固件回 err：整行被拒绝，参数未写入");

    public static CommandResult FromReport(PidParameterSet report) => new(
        CommandOutcome.Ok,
        report,
        "已回读 " + (report?.Count ?? 0) + "/" + PidParameterCatalog.All.Count + " 个参数");

    public static CommandResult TimedOut(int timeoutMs) => new(
        CommandOutcome.Timeout,
        null,
        "已发送，未确认（" + timeoutMs + " ms 内没有收到对应应答）");

    public static CommandResult WasDisconnected() => new(
        CommandOutcome.Disconnected,
        null,
        "连接已断开，命令未确认");

    public static CommandResult WasCancelled() => new(CommandOutcome.Cancelled, null, "已取消");

    public static CommandResult WasNotSent(string reason) => new(
        CommandOutcome.NotSent,
        null,
        "未发出：" + reason);
}
