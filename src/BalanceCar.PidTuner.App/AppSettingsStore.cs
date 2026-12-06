using System.Text.Json;

namespace BalanceCar.PidTuner.App;

/// <summary>本地界面设置，与"参数配置"分开存。</summary>
public sealed class AppSettings
{
    public string PortName { get; set; } = string.Empty;

    /// <summary>串口模式默认 230400-8-N-1（与固件 USART3 / 模块 UART 保持一致）。</summary>
    public int BaudRate { get; set; } = 230400;

    public int DataBits { get; set; } = 8;

    public string Parity { get; set; } = "None";

    public string StopBits { get; set; } = "1";

    public bool HexView { get; set; }

    /// <summary>true = BLE 直连，false = 串口。默认 BLE：这套车的模块是 BLE（FFE0/FFE1），没有 COM 口。</summary>
    public bool BleMode { get; set; } = true;

    /// <summary>上次连过的 BLE 设备名（扫描后优先选中它）。</summary>
    public string BleDeviceName { get; set; } = string.Empty;
}

public static class AppSettingsStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "BalanceCar.PidTuner",
        "app-settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                string json = File.ReadAllText(FilePath);
                AppSettings settings = JsonSerializer.Deserialize<AppSettings>(json);
                if (settings != null)
                {
                    return settings;
                }
            }
        }
        catch (Exception)
        {
            // 设置文件坏了不该阻止程序启动。
        }

        return new AppSettings();
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            string directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(FilePath, JsonSerializer.Serialize(settings, Options));
        }
        catch (Exception)
        {
            // 写不进去就算了，下一次关闭再试。
        }
    }
}
