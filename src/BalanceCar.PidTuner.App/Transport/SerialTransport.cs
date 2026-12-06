using System.Collections.Concurrent;
using System.IO.Ports;

namespace BalanceCar.PidTuner.Transport;

/// <summary>串口打开失败时抛这个，Message 是给人看的中文说明。</summary>
public sealed class SerialTransportException : Exception
{
    public SerialTransportException(string message, Exception inner = null) : base(message, inner)
    {
    }
}

/// <summary>
/// 串口字节流传输层。只负责"收发字节"：
///  - 读：独立线程阻塞 Read，收到多少就抛多少（半帧/粘帧交给 LineFramer）；
///  - 写：独立线程 + 队列，避免 UI 线程被蓝牙链路卡住；
///  - 异常：端口被占用、蓝牙掉线、模块被拔，统一转成 Faulted + Closed 事件，
///    由界面决定怎么显示、什么时候允许重连。
/// </summary>
public sealed class SerialTransport : IByteTransport
{
    private readonly object _sync = new();
    private SerialPort _port;
    private BlockingCollection<byte[]> _writeQueue;
    private Thread _readThread;
    private Thread _writeThread;
    private volatile bool _running;
    private int _closeNotified;
    private bool _disposed;

    public event Action<byte[]> DataReceived;

    public event Action<string, Exception> Faulted;

    public event Action Closed;

    public bool IsOpen
    {
        get
        {
            SerialPort port = _port;
            return _running && port != null && port.IsOpen;
        }
    }

    public string Description =>
        string.IsNullOrEmpty(PortName)
            ? "串口未打开"
            : PortName + " " + BaudRate + "-8N1";

    public string PortName { get; private set; } = string.Empty;

    public int BaudRate { get; private set; }

    public void Open(SerialSettings settings)
    {
        if (settings == null)
        {
            throw new ArgumentNullException(nameof(settings));
        }

        if (string.IsNullOrWhiteSpace(settings.PortName))
        {
            throw new SerialTransportException("请先选择 COM 口。");
        }

        if (IsOpen)
        {
            throw new SerialTransportException("串口已经打开。");
        }

        var port = new SerialPort(
            settings.PortName,
            settings.BaudRate,
            settings.Parity,
            settings.DataBits,
            settings.StopBits)
        {
            Handshake = settings.Handshake,
            ReadTimeout = 100,
            WriteTimeout = 1500,
            DtrEnable = false,
            RtsEnable = false,
        };

        try
        {
            port.Open();
        }
        catch (UnauthorizedAccessException ex)
        {
            port.Dispose();
            throw new SerialTransportException(
                settings.PortName + " 无法打开：端口被其它程序占用，或蓝牙模块已经断开。",
                ex);
        }
        catch (IOException ex)
        {
            port.Dispose();
            throw new SerialTransportException(
                settings.PortName + " 打不开：" + ex.Message +
                "（JDY33 的虚拟串口常见于模块未连接、未配对或已被拔出）",
                ex);
        }
        catch (ArgumentException ex)
        {
            port.Dispose();
            throw new SerialTransportException("串口参数非法：" + ex.Message, ex);
        }

        lock (_sync)
        {
            _port = port;
            PortName = settings.PortName;
            BaudRate = settings.BaudRate;
            _writeQueue = new BlockingCollection<byte[]>(new ConcurrentQueue<byte[]>());
            Interlocked.Exchange(ref _closeNotified, 0);
            _running = true;

            _readThread = new Thread(ReadLoop)
            {
                IsBackground = true,
                Name = "PidTuner.SerialRead",
            };
            _writeThread = new Thread(WriteLoop)
            {
                IsBackground = true,
                Name = "PidTuner.SerialWrite",
            };
            _readThread.Start();
            _writeThread.Start();
        }
    }

    /// <summary>把一帧字节排进发送队列。写线程会按顺序真正写串口。</summary>
    public void Write(byte[] data)
    {
        if (data == null || data.Length == 0)
        {
            return;
        }

        BlockingCollection<byte[]> queue = _writeQueue;
        if (!_running || queue == null)
        {
            throw new InvalidOperationException("串口未打开。");
        }

        if (!queue.TryAdd(data))
        {
            throw new InvalidOperationException("串口发送队列已关闭。");
        }
    }

    public void Close()
    {
        SerialPort port;
        BlockingCollection<byte[]> queue;
        Thread readThread;
        Thread writeThread;

        lock (_sync)
        {
            port = _port;
            queue = _writeQueue;
            readThread = _readThread;
            writeThread = _writeThread;
            _port = null;
            _writeQueue = null;
            _readThread = null;
            _writeThread = null;
        }

        bool wasRunning = _running;
        _running = false;

        try
        {
            queue?.CompleteAdding();
        }
        catch (ObjectDisposedException)
        {
        }
        catch (InvalidOperationException)
        {
        }

        try
        {
            if (port != null && port.IsOpen)
            {
                port.Close();
            }
        }
        catch (Exception)
        {
            // 蓝牙掉线时 Close() 自己也可能抛异常，这里只求把句柄放掉。
        }

        JoinQuietly(readThread);
        JoinQuietly(writeThread);

        try
        {
            port?.Dispose();
        }
        catch (Exception)
        {
        }

        try
        {
            queue?.Dispose();
        }
        catch (Exception)
        {
        }

        if (wasRunning && Interlocked.Exchange(ref _closeNotified, 1) == 0)
        {
            Closed?.Invoke();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Close();
    }

    private void ReadLoop()
    {
        var buffer = new byte[1024];

        try
        {
            while (_running)
            {
                SerialPort port = _port;
                if (port == null)
                {
                    break;
                }

                int read;
                try
                {
                    read = port.Read(buffer, 0, buffer.Length);
                }
                catch (TimeoutException)
                {
                    continue;
                }

                if (read <= 0)
                {
                    continue;
                }

                var chunk = new byte[read];
                Buffer.BlockCopy(buffer, 0, chunk, 0, read);

                try
                {
                    DataReceived?.Invoke(chunk);
                }
                catch (Exception ex)
                {
                    FaultAndClose("接收回调异常：" + ex.Message, ex);
                    return;
                }
            }
        }
        catch (Exception ex)
        {
            if (_running)
            {
                FaultAndClose("串口读取失败，连接可能已经断开：" + ex.Message, ex);
                return;
            }
        }

        // 正常退出（_running 被置 false）：让 Close() 负责收尾和事件。
    }

    private void WriteLoop()
    {
        BlockingCollection<byte[]> queue = _writeQueue;
        if (queue == null)
        {
            return;
        }

        try
        {
            foreach (byte[] data in queue.GetConsumingEnumerable())
            {
                SerialPort port = _port;
                if (port == null || !_running)
                {
                    return;
                }

                try
                {
                    port.Write(data, 0, data.Length);
                }
                catch (Exception ex)
                {
                    if (_running)
                    {
                        FaultAndClose("串口发送失败，连接可能已经断开：" + ex.Message, ex);
                    }

                    return;
                }
            }
        }
        catch (ObjectDisposedException)
        {
        }
        catch (InvalidOperationException)
        {
        }
    }

    private void FaultAndClose(string message, Exception exception)
    {
        if (Interlocked.Exchange(ref _closeNotified, 1) != 0)
        {
            return;
        }

        _running = false;

        BlockingCollection<byte[]> queue = _writeQueue;
        SerialPort port = _port;

        try
        {
            queue?.CompleteAdding();
        }
        catch (Exception)
        {
        }

        try
        {
            port?.Close();
        }
        catch (Exception)
        {
        }

        Faulted?.Invoke(message, exception);
        Closed?.Invoke();
    }

    private static void JoinQuietly(Thread thread)
    {
        if (thread == null || thread == Thread.CurrentThread)
        {
            return;
        }

        try
        {
            thread.Join(800);
        }
        catch (Exception)
        {
        }
    }
}
