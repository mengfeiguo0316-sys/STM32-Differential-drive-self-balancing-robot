using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;

namespace BalanceCar.PidTuner.Transport;

public sealed class BleTransportException : Exception
{
    public BleTransportException(string message, Exception inner = null) : base(message, inner)
    {
    }
}

/// <summary>
/// BLE 串口透传（HM-10 / JDY 一类模块的 FFE0 服务）：
///  - 写：向特征 FFE1（或 FFE2）Write/WriteWithoutResponse，按 MTU 分片；
///  - 读：订阅 FFE1 的 Notify，收到多少抛多少（半帧/粘帧交给 LineFramer）；
///  - 掉线：监听 ConnectionStatusChanged → Faulted/Closed，不隐藏错误。
///
/// 这条通道和 SerialTransport 实现同一个 IByteTransport，所以协议层完全不需要改。
/// </summary>
public sealed class BleTransport : IByteTransport
{
    private static readonly Guid UartServiceUuid = new("0000ffe0-0000-1000-8000-00805f9b34fb");
    private static readonly Guid UartCharacteristicUuid = new("0000ffe1-0000-1000-8000-00805f9b34fb");
    private static readonly Guid SecondaryCharacteristicUuid = new("0000ffe2-0000-1000-8000-00805f9b34fb");

    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private BluetoothLEDevice _device;
    private GattDeviceService _uartService;
    private GattCharacteristic _uart;
    private GattCharacteristic _secondary;
    private GattSession _session;
    private volatile bool _open;
    private int _closeNotified;
    private string _name = string.Empty;

    public event Action<byte[]> DataReceived;

    public event Action<string, Exception> Faulted;

    public event Action Closed;

    public bool IsOpen =>
        _open && _device != null && _device.ConnectionStatus == BluetoothConnectionStatus.Connected;

    public string Description => string.IsNullOrEmpty(_name) ? "BLE 未连接" : "BLE：" + _name;

    /// <summary>协商后的 ATT PDU 大小（默认 23，即一次最多 20 字节负载）。</summary>
    public ushort MaxPduSize => _session?.MaxPduSize ?? 23;

    public async Task OpenAsync(ulong address, string name, CancellationToken cancellationToken = default)
    {
        Close();
        _name = string.IsNullOrWhiteSpace(name) ? address.ToString("X12") : name;
        _closeNotified = 0;

        BluetoothLEDevice device = null;
        try
        {
            // Windows 对 GATT 服务有缓存/占用，短时间内重连很容易拿到 AccessDenied；
            // 这里对"连接+枚举+订阅"整体重试一次，中间留出释放时间。
            GattCommunicationStatus lastStatus = GattCommunicationStatus.Success;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                device = await BluetoothLEDevice.FromBluetoothAddressAsync(address).AsTask(cancellationToken);
                if (device == null)
                {
                    throw new BleTransportException(
                        "找不到 BLE 设备 " + _name + "（可能已关机、超出范围，或被手机 APP 占用）。");
                }

                _device = device;
                _device.ConnectionStatusChanged += OnConnectionStatusChanged;

                GattDeviceServicesResult services =
                    await device.GetGattServicesAsync(BluetoothCacheMode.Uncached).AsTask(cancellationToken);

                if (services.Status == GattCommunicationStatus.Success && services.Services != null)
                {
                    _uartService = services.Services.FirstOrDefault(service => service.Uuid == UartServiceUuid);
                    if (_uartService != null)
                    {
                        GattCharacteristicsResult characteristics =
                            await _uartService.GetCharacteristicsAsync(BluetoothCacheMode.Uncached).AsTask(cancellationToken);

                        if (characteristics.Status == GattCommunicationStatus.Success &&
                            characteristics.Characteristics != null)
                        {
                            _uart = characteristics.Characteristics.FirstOrDefault(c => c.Uuid == UartCharacteristicUuid)
                                    ?? characteristics.Characteristics.FirstOrDefault(IsBidirectional);

                            _secondary = characteristics.Characteristics
                                .FirstOrDefault(c => c.Uuid == SecondaryCharacteristicUuid);

                            if (_uart != null)
                            {
                                GattCommunicationStatus notifyStatus =
                                    await _uart.WriteClientCharacteristicConfigurationDescriptorAsync(
                                        GattClientCharacteristicConfigurationDescriptorValue.Notify).AsTask(cancellationToken);
                                if (notifyStatus == GattCommunicationStatus.Success)
                                {
                                    break;
                                }

                                lastStatus = notifyStatus;
                            }
                            else
                            {
                                throw new BleTransportException("FFE0 服务里找不到可写且可通知的特征（FFE1）。");
                            }
                        }
                        else
                        {
                            lastStatus = characteristics.Status;
                        }
                    }
                    else
                    {
                        throw new BleTransportException(
                            "这个 BLE 设备没有 FFE0 串口透传服务（不是 HM-10/JDY 这类模块，无法透传字节）。");
                    }
                }
                else
                {
                    lastStatus = services.Status;
                }

                // 失败：彻底释放后重试一次。
                DisposeDevice();
                await Task.Delay(700, cancellationToken).ConfigureAwait(false);
            }

            if (_uart == null)
            {
                throw new BleTransportException("连接 BLE 失败：GATT 服务/特征不可用（" + lastStatus + "）。" +
                                                "常见原因：上一次连接还没释放干净，稍等 2 秒再点连接。");
            }

            _uart.ValueChanged += OnValueChanged;

            try
            {
                _session = await GattSession.FromDeviceIdAsync(device.BluetoothDeviceId).AsTask(cancellationToken);
                _session.MaintainConnection = true;
            }
            catch (Exception)
            {
                // 拿不到 GattSession 也能跑，只是分片大小退化为默认 20 字节。
            }

            _open = true;
        }
        catch (BleTransportException)
        {
            DisposeDevice();
            throw;
        }
        catch (Exception ex)
        {
            DisposeDevice();
            throw new BleTransportException("连接 BLE 失败：" + ex.Message, ex);
        }
    }

    /// <summary>模块是否有第二写通道 FFE2（有些模块用它做 UART 输入）。</summary>
    public bool HasSecondaryChannel => _secondary != null;

    /// <summary>
    /// 诊断用：按指定通道/写方式发一小段数据，返回状态字符串。
    /// channel：0 = FFE1 无响应写，1 = FFE1 有响应写，2 = FFE2 无响应写。
    /// </summary>
    public async Task<string> ProbeWriteAsync(byte[] data, int channel)
    {
        GattCharacteristic characteristic = channel == 2 ? _secondary : _uart;
        if (characteristic == null || !_open)
        {
            return "通道不可用";
        }

        GattWriteOption option = channel == 1
            ? GattWriteOption.WriteWithResponse
            : GattWriteOption.WriteWithoutResponse;

        try
        {
            GattWriteResult result = await characteristic.WriteValueWithResultAsync(data.AsBuffer(), option);
            return result.Status.ToString();
        }
        catch (Exception ex)
        {
            return "异常：" + ex.Message;
        }
    }

    public void Write(byte[] data)
    {
        if (data == null || data.Length == 0)
        {
            return;
        }

        if (!_open)
        {
            throw new InvalidOperationException("蓝牙未连接。");
        }

        _ = WriteCoreAsync(data);
    }

    private async Task WriteCoreAsync(byte[] data)
    {
        await _writeGate.WaitAsync().ConfigureAwait(false);
        try
        {
            GattCharacteristic uart = _uart;
            if (uart == null || !_open)
            {
                return;
            }

            int chunkSize = Math.Max(20, MaxPduSize - 3);
            for (int offset = 0; offset < data.Length; offset += chunkSize)
            {
                int count = Math.Min(chunkSize, data.Length - offset);
                var slice = new byte[count];
                Buffer.BlockCopy(data, offset, slice, 0, count);

                GattWriteResult writeResult = await uart
                    .WriteValueWithResultAsync(slice.AsBuffer(), GattWriteOption.WriteWithoutResponse)
                    .AsTask()
                    .ConfigureAwait(false);

                if (writeResult.Status != GattCommunicationStatus.Success)
                {
                    ReportFault("BLE 写入失败：" + writeResult.Status);
                    return;
                }
            }
        }
        catch (Exception ex)
        {
            ReportFault("BLE 写入异常：" + ex.Message, ex);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public void Close()
    {
        bool wasOpen = _open;
        _open = false;

        if (_uart != null)
        {
            try
            {
                _uart.ValueChanged -= OnValueChanged;
            }
            catch (Exception)
            {
            }
        }

        DisposeDevice();

        if (wasOpen && Interlocked.Exchange(ref _closeNotified, 1) == 0)
        {
            Closed?.Invoke();
        }
    }

    public void Dispose()
    {
        Close();
        _writeGate.Dispose();
    }

    private static bool IsBidirectional(GattCharacteristic characteristic)
    {
        GattCharacteristicProperties properties = characteristic.CharacteristicProperties;
        bool canWrite = properties.HasFlag(GattCharacteristicProperties.Write) ||
                        properties.HasFlag(GattCharacteristicProperties.WriteWithoutResponse);
        bool canNotify = properties.HasFlag(GattCharacteristicProperties.Notify) ||
                         properties.HasFlag(GattCharacteristicProperties.Indicate);
        return canWrite && canNotify;
    }

    private void OnValueChanged(GattCharacteristic sender, GattValueChangedEventArgs args)
    {
        try
        {
            byte[] data = args.CharacteristicValue.ToArray();
            if (data.Length > 0)
            {
                DataReceived?.Invoke(data);
            }
        }
        catch (Exception ex)
        {
            ReportFault("BLE 接收异常：" + ex.Message, ex);
        }
    }

    private void OnConnectionStatusChanged(BluetoothLEDevice sender, object args)
    {
        if (sender.ConnectionStatus != BluetoothConnectionStatus.Disconnected || !_open)
        {
            return;
        }

        _open = false;
        Faulted?.Invoke("BLE 连接已断开（模块断电、超出范围或被手机占用）。", null);
        if (Interlocked.Exchange(ref _closeNotified, 1) == 0)
        {
            Closed?.Invoke();
        }
    }

    private void ReportFault(string message, Exception exception = null)
    {
        Faulted?.Invoke(message, exception);
    }

    private void DisposeDevice()
    {
        try
        {
            if (_device != null)
            {
                _device.ConnectionStatusChanged -= OnConnectionStatusChanged;
            }
        }
        catch (Exception)
        {
        }

        try
        {
            if (_session != null)
            {
                _session.MaintainConnection = false;
            }

            _session?.Dispose();
        }
        catch (Exception)
        {
        }

        _session = null;
        _uart = null;
        _secondary = null;

        try
        {
            _uartService?.Dispose();
        }
        catch (Exception)
        {
        }

        _uartService = null;

        try
        {
            _device?.Dispose();
        }
        catch (Exception)
        {
        }

        _device = null;
    }
}
