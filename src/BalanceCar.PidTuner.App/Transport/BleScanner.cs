using System.Threading;
using Windows.Devices.Bluetooth.Advertisement;

namespace BalanceCar.PidTuner.Transport;

/// <summary>扫描到的一个 BLE 设备。</summary>
public sealed record BleDeviceInfo(ulong Address, string Name, short Rssi)
{
    public string Display => Name + "  [" + Address.ToString("X12") + "]  " + Rssi + "dBm";
}

/// <summary>
/// 只读 BLE 扫描：只收广播，不配对、不连接。用来在界面上选设备。
/// </summary>
public static class BleScanner
{
    public static async Task<IReadOnlyList<BleDeviceInfo>> ScanAsync(
        TimeSpan duration,
        CancellationToken cancellationToken = default)
    {
        var found = new Dictionary<ulong, BleDeviceInfo>();
        var watcher = new BluetoothLEAdvertisementWatcher
        {
            ScanningMode = BluetoothLEScanningMode.Active,
        };

        watcher.Received += (_, args) =>
        {
            string name = args.Advertisement.LocalName;
            if (string.IsNullOrWhiteSpace(name))
            {
                return;
            }

            lock (found)
            {
                found[args.BluetoothAddress] = new BleDeviceInfo(
                    args.BluetoothAddress,
                    name.Trim(),
                    args.RawSignalStrengthInDBm);
            }
        };

        watcher.Start();
        try
        {
            await Task.Delay(duration, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            try
            {
                watcher.Stop();
            }
            catch (Exception)
            {
            }
        }

        List<BleDeviceInfo> devices;
        lock (found)
        {
            devices = found.Values.ToList();
        }

        return devices
            .OrderByDescending(device => device.Name.Contains("WHEELTEC", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(device => device.Rssi)
            .ToList();
    }
}
