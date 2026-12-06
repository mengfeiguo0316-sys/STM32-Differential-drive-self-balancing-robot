using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;

namespace BleProbe;

/// <summary>
/// BLE 链路诊断（不改固件、不改模块配置）：
///   listen  —— 只订阅通知，看模块会不会主动发数据（例如固件遥测）
///   loop    —— 依次往 FFE1(无响应写)、FFE1(有响应写)、FFE2(无响应写) 发同一个测试串，看哪条路有回音
/// 波特率/接线/固件这三段问题可以靠这两个实验分开。
/// </summary>
internal sealed class BleDiag
{
    private static readonly Guid UartServiceUuid = new("0000ffe0-0000-1000-8000-00805f9b34fb");
    private static readonly Guid Ffe1Uuid = new("0000ffe1-0000-1000-8000-00805f9b34fb");
    private static readonly Guid Ffe2Uuid = new("0000ffe2-0000-1000-8000-00805f9b34fb");

    private readonly List<(DateTime At, byte[] Data)> _received = new();

    public async Task<int> ListenAsync(ulong address, int seconds)
    {
        if (!await ConnectAsync(address))
        {
            return 2;
        }

        Console.WriteLine($"只监听 {seconds} 秒（不发任何数据）…");
        await Task.Delay(TimeSpan.FromSeconds(seconds));
        DumpReceived();
        return _received.Count > 0 ? 0 : 1;
    }

    public async Task<int> LoopAsync(ulong address, int waitSeconds)
    {
        if (!await ConnectAsync(address))
        {
            return 2;
        }

        byte[] payload = Encoding.ASCII.GetBytes("LOOP123\r\n");

        await TryWriteAsync("FFE1 WriteWithoutResponse", _ffe1, payload, GattWriteOption.WriteWithoutResponse, waitSeconds);
        await TryWriteAsync("FFE1 Write(带响应)", _ffe1, payload, GattWriteOption.WriteWithResponse, waitSeconds);
        if (_ffe2 != null)
        {
            await TryWriteAsync("FFE2 WriteWithoutResponse", _ffe2, payload, GattWriteOption.WriteWithoutResponse, waitSeconds);
        }

        DumpReceived();
        return _received.Count > 0 ? 0 : 1;
    }

    private GattCharacteristic _ffe1;
    private GattCharacteristic _ffe2;
    private BluetoothLEDevice _device;

    private async Task<bool> ConnectAsync(ulong address)
    {
        _device = await BluetoothLEDevice.FromBluetoothAddressAsync(address);
        if (_device == null)
        {
            Console.WriteLine("找不到设备。");
            return false;
        }

        GattDeviceServicesResult services = await _device.GetGattServicesAsync(BluetoothCacheMode.Uncached);
        GattDeviceService uart = services.Services?.FirstOrDefault(s => s.Uuid == UartServiceUuid);
        if (uart == null)
        {
            Console.WriteLine("没有 FFE0 服务。");
            return false;
        }

        GattCharacteristicsResult characteristics = await uart.GetCharacteristicsAsync(BluetoothCacheMode.Uncached);
        _ffe1 = characteristics.Characteristics?.FirstOrDefault(c => c.Uuid == Ffe1Uuid);
        _ffe2 = characteristics.Characteristics?.FirstOrDefault(c => c.Uuid == Ffe2Uuid);

        if (_ffe1 == null)
        {
            Console.WriteLine("没有 FFE1 特征。");
            return false;
        }

        _ffe1.ValueChanged += (_, args) =>
        {
            byte[] data = args.CharacteristicValue.ToArray();
            lock (_received)
            {
                _received.Add((DateTime.Now, data));
            }

            Console.WriteLine("  [收到 " + data.Length + " 字节] " + Escape(data));
        };

        GattCommunicationStatus status = await _ffe1
            .WriteClientCharacteristicConfigurationDescriptorAsync(
                GattClientCharacteristicConfigurationDescriptorValue.Notify);

        Console.WriteLine("已连接：名称=" + _device.Name +
                          "  状态=" + _device.ConnectionStatus +
                          "  FFE1 订阅=" + status +
                          "  FFE2=" + (_ffe2 != null ? "有" : "无"));
        return status == GattCommunicationStatus.Success;
    }

    private async Task TryWriteAsync(string label, GattCharacteristic characteristic, byte[] payload, GattWriteOption option, int waitSeconds)
    {
        if (characteristic == null)
        {
            return;
        }

        int before;
        lock (_received)
        {
            before = _received.Count;
        }

        GattWriteResult result = await characteristic.WriteValueWithResultAsync(payload.AsBuffer(), option);
        Console.WriteLine($"{label}：发送 \"{Escape(payload)}\" → {result.Status}");

        await Task.Delay(TimeSpan.FromSeconds(waitSeconds));

        int after;
        lock (_received)
        {
            after = _received.Count;
        }

        if (after == before)
        {
            Console.WriteLine("   （这一路没有回音）");
        }
    }

    private void DumpReceived()
    {
        int count;
        int bytes = 0;
        lock (_received)
        {
            count = _received.Count;
            bytes = _received.Sum(item => item.Data.Length);
        }

        Console.WriteLine();
        Console.WriteLine($"共收到 {count} 包 / {bytes} 字节。");
        if (count == 0)
        {
            Console.WriteLine("说明：模块没有把任何 UART 数据发上来（或 UART 那头根本没东西/没接线）。");
        }
    }

    private static string Escape(byte[] data)
    {
        var builder = new StringBuilder();
        foreach (byte value in data)
        {
            if (value == (byte)'\r')
            {
                builder.Append("\\r");
            }
            else if (value == (byte)'\n')
            {
                builder.Append("\\n");
            }
            else if (value >= 0x20 && value <= 0x7E)
            {
                builder.Append((char)value);
            }
            else
            {
                builder.Append("\\x").Append(value.ToString("X2"));
            }
        }

        return builder.ToString();
    }
}
