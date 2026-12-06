using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;

namespace BleProbe;

/// <summary>把某个 BLE 设备的 GATT 服务/特征打印出来（只读，不写数据）。</summary>
internal sealed class GattDump
{
    public async Task DumpAsync(ulong address)
    {
        try
        {
            using BluetoothLEDevice device = await BluetoothLEDevice.FromBluetoothAddressAsync(address);
            if (device == null)
            {
                Console.WriteLine("取不到 BluetoothLEDevice（可能不可连接）。");
                return;
            }

            Console.WriteLine($"  名称={device.Name}  连接状态={device.ConnectionStatus}");

            GattDeviceServicesResult services = await device.GetGattServicesAsync(BluetoothCacheMode.Uncached);
            Console.WriteLine($"  服务枚举状态={services.Status} 数量={services.Services?.Count ?? 0}");

            if (services.Services == null)
            {
                return;
            }

            foreach (GattDeviceService service in services.Services)
            {
                Console.WriteLine($"  [服务] {service.Uuid}");
                GattCharacteristicsResult characteristics =
                    await service.GetCharacteristicsAsync(BluetoothCacheMode.Uncached);

                if (characteristics.Characteristics == null)
                {
                    Console.WriteLine("     (无特征)");
                    continue;
                }

                foreach (GattCharacteristic characteristic in characteristics.Characteristics)
                {
                    Console.WriteLine($"     - 特征 {characteristic.Uuid}  属性={characteristic.CharacteristicProperties}");
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine("  异常：" + ex.Message);
        }
    }
}
