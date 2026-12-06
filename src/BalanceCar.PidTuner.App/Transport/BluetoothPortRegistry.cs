using System.Text;
using Microsoft.Win32;

namespace BalanceCar.PidTuner.Transport;

/// <summary>一个"蓝牙串口"：COM 口名 + 对端蓝牙设备名（例如 WHEELTEC）。</summary>
public sealed record BluetoothSerialPort(string PortName, string DeviceName)
{
    public string Display => string.IsNullOrEmpty(DeviceName)
        ? PortName + "（蓝牙）"
        : PortName + "（蓝牙：" + DeviceName + "）";
}

/// <summary>
/// 从注册表识别"蓝牙链接上的标准串行"端口，并解析出对端设备名。
///
/// 原理：Windows 把经典蓝牙 SPP 服务实例登记在
///   HKLM\SYSTEM\CurrentControlSet\Enum\BTHENUM\{00001101-...}\&lt;实例&gt;\Device Parameters\PortName
/// 实例名的最后一段带对端 MAC；配对设备名在
///   HKLM\SYSTEM\CurrentControlSet\Services\BTHPORT\Parameters\Devices\&lt;mac&gt;\Name（UTF-8 字节）
/// 纯 BLE（GATT）设备不会有 SPP 实例，也就不会有 COM 口 —— 这一点本类会明确返回"没找到"。
/// </summary>
public static class BluetoothPortRegistry
{
    private const string SppServicePrefix = "{00001101-0000-1000-8000-00805f9b34fb}";
    private const string BthEnumPath = @"SYSTEM\CurrentControlSet\Enum\BTHENUM";
    private const string BthPortDevicesPath = @"SYSTEM\CurrentControlSet\Services\BTHPORT\Parameters\Devices";

    /// <summary>返回本机所有蓝牙 SPP 串口；读注册表失败时返回空列表，不影响其它端口的使用。</summary>
    public static IReadOnlyList<BluetoothSerialPort> GetSerialPorts()
    {
        var result = new List<BluetoothSerialPort>();

        try
        {
            using RegistryKey bthEnum = Registry.LocalMachine.OpenSubKey(BthEnumPath);
            if (bthEnum == null)
            {
                return result;
            }

            foreach (string serviceKeyName in bthEnum.GetSubKeyNames())
            {
                if (!serviceKeyName.StartsWith(SppServicePrefix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                using RegistryKey service = bthEnum.OpenSubKey(serviceKeyName);
                if (service == null)
                {
                    continue;
                }

                foreach (string instanceName in service.GetSubKeyNames())
                {
                    string portName = null;
                    using (RegistryKey deviceParameters = service.OpenSubKey(instanceName + @"\Device Parameters"))
                    {
                        portName = deviceParameters?.GetValue("PortName") as string;
                    }

                    if (string.IsNullOrWhiteSpace(portName))
                    {
                        continue;
                    }

                    string mac = ExtractMac(instanceName);
                    string deviceName = GetPairedDeviceName(mac);
                    result.Add(new BluetoothSerialPort(portName.Trim(), deviceName));
                }
            }
        }
        catch (Exception)
        {
            // 注册表被策略限制时降级为"识别不到蓝牙端口"，其它功能照常。
        }

        return result;
    }

    /// <summary>本机所有已配对蓝牙设备名（不看有没有串口服务）。</summary>
    public static IReadOnlyList<string> GetPairedDeviceNames()
    {
        var names = new List<string>();

        try
        {
            using RegistryKey devices = Registry.LocalMachine.OpenSubKey(BthPortDevicesPath);
            if (devices == null)
            {
                return names;
            }

            foreach (string mac in devices.GetSubKeyNames())
            {
                string name = GetPairedDeviceName(mac);
                if (!string.IsNullOrWhiteSpace(name))
                {
                    names.Add(name);
                }
            }
        }
        catch (Exception)
        {
        }

        return names;
    }

    /// <summary>配对设备里是否存在某个名字（不区分大小写，做包含匹配）。</summary>
    public static bool HasPairedDeviceLike(string keyword)
    {
        if (string.IsNullOrWhiteSpace(keyword))
        {
            return false;
        }

        foreach (string name in GetPairedDeviceNames())
        {
            if (name.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string ExtractMac(string instanceName)
    {
        // 例："7&393ed2e0&0&625B80844BD0_C00000000" -> "625b80844bd0"
        int underscore = instanceName.IndexOf('_');
        string head = underscore > 0 ? instanceName[..underscore] : instanceName;
        int ampersand = head.LastIndexOf('&');
        string candidate = ampersand >= 0 ? head[(ampersand + 1)..] : head;

        if (candidate.Length != 12 || candidate == "000000000000")
        {
            return null;
        }

        foreach (char c in candidate)
        {
            if (!Uri.IsHexDigit(c))
            {
                return null;
            }
        }

        return candidate.ToLowerInvariant();
    }

    private static string GetPairedDeviceName(string mac)
    {
        if (string.IsNullOrWhiteSpace(mac))
        {
            return null;
        }

        try
        {
            using RegistryKey key = Registry.LocalMachine.OpenSubKey(BthPortDevicesPath + "\\" + mac);
            if (key?.GetValue("Name") is byte[] bytes && bytes.Length > 0)
            {
                string name = Encoding.UTF8.GetString(bytes).TrimEnd('\0').Trim();
                return string.IsNullOrWhiteSpace(name) ? null : name;
            }
        }
        catch (Exception)
        {
        }

        return null;
    }
}
