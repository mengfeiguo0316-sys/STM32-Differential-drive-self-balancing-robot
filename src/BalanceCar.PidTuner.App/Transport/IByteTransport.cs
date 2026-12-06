namespace BalanceCar.PidTuner.Transport;

/// <summary>
/// 字节收发通道的公共契约。协议层（TunerSession）只依赖这个接口，
/// 因此"蓝牙 BLE 直连"和"虚拟串口"可以互换，PID 协议完全不用改。
/// </summary>
public interface IByteTransport : IDisposable
{
    bool IsOpen { get; }

    /// <summary>给界面显示的一句话（例如 "COM9 115200-8N1" 或 "WHEELTEC-IOS (BLE)"）。</summary>
    string Description { get; }

    event Action<byte[]> DataReceived;

    event Action<string, Exception> Faulted;

    event Action Closed;

    void Write(byte[] data);

    void Close();
}
