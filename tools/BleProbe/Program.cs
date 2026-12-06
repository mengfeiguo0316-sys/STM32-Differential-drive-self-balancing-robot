using System.Text;
using BalanceCar.PidTuner.Transport;

namespace BleProbe;

/// <summary>
/// 只读 BLE 探针：
///   BleProbe                 —— 扫描 12 秒，列出附近 BLE 设备，并对名字含 WHEELTEC 的设备枚举 GATT
///   BleProbe transport       —— 用上位机同一套 BleTransport 连上，发一条 "get"，看有没有回包
///   BleProbe listen [秒]     —— 只订阅通知、不发数据，看模块会不会主动上报（例如固件遥测）
///   BleProbe loop [秒]       —— 依次用 FFE1(无响应)/FFE1(有响应)/FFE2 发 "LOOP123"，看哪路有回音
/// 不写 Flash、不改配对状态。loop 模式配合"模块 TXD 与 RXD 短接"可验证 BLE↔模块 UART 这一段。
/// </summary>
internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        if (args.Length > 0 && args[0].Equals("transport", StringComparison.OrdinalIgnoreCase))
        {
            return await TransportTestAsync();
        }

        if (args.Length > 0 &&
            (args[0].Equals("listen", StringComparison.OrdinalIgnoreCase) ||
             args[0].Equals("loop", StringComparison.OrdinalIgnoreCase)))
        {
            return await DiagnosticAsync(args);
        }

        return await ScanAndDumpAsync(args);
    }

    private static async Task<int> DiagnosticAsync(string[] args)
    {
        bool listen = args[0].Equals("listen", StringComparison.OrdinalIgnoreCase);
        int seconds = args.Length > 1 && int.TryParse(args[1], out int s) ? Math.Clamp(s, 1, 60) : 5;

        Console.WriteLine("扫描 WHEELTEC BLE 设备…");
        IReadOnlyList<BleDeviceInfo> devices = await BleScanner.ScanAsync(TimeSpan.FromSeconds(10));
        BleDeviceInfo target = devices.FirstOrDefault(d => d.Name.Contains("WHEELTEC", StringComparison.OrdinalIgnoreCase));

        if (target == null)
        {
            Console.WriteLine("没找到 WHEELTEC 设备。");
            return 1;
        }

        Console.WriteLine("找到：" + target.Display);
        var diagnostic = new BleDiag();
        return listen
            ? await diagnostic.ListenAsync(target.Address, seconds)
            : await diagnostic.LoopAsync(target.Address, seconds);
    }

    private static async Task<int> TransportTestAsync()
    {
        Console.WriteLine("扫描 WHEELTEC BLE 设备…");
        IReadOnlyList<BleDeviceInfo> devices = await BleScanner.ScanAsync(TimeSpan.FromSeconds(10));
        BleDeviceInfo target = devices.FirstOrDefault(d => d.Name.Contains("WHEELTEC", StringComparison.OrdinalIgnoreCase));

        if (target == null)
        {
            Console.WriteLine("没找到 WHEELTEC 设备。附近设备：");
            foreach (BleDeviceInfo device in devices.Take(10))
            {
                Console.WriteLine("  " + device.Display);
            }

            return 1;
        }

        Console.WriteLine("找到：" + target.Display);

        using var transport = new BleTransport();
        int receivedBytes = 0;
        var receivedText = new StringBuilder();

        transport.DataReceived += data =>
        {
            receivedBytes += data.Length;
            lock (receivedText)
            {
                receivedText.Append(Encoding.ASCII.GetString(data));
            }
        };
        transport.Faulted += (message, _) => Console.WriteLine("[Faulted] " + message);
        transport.Closed += () => Console.WriteLine("[Closed] 连接已关闭");

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await transport.OpenAsync(target.Address, target.Name, cts.Token);
            Console.WriteLine("已连接：" + transport.Description + "  MTU=" + transport.MaxPduSize);

            byte[] get = Encoding.ASCII.GetBytes("get\r\n");
            transport.Write(get);
            Console.WriteLine("已发送 " + get.Length + " 字节：get\\r\\n，等待 5 秒看回包…");

            await Task.Delay(TimeSpan.FromSeconds(5));

            lock (receivedText)
            {
                Console.WriteLine("收到 " + receivedBytes + " 字节：" +
                                  (receivedBytes == 0 ? "(无)" : receivedText.ToString().Replace("\r", "\\r").Replace("\n", "\\n")));
            }

            transport.Close();
            Console.WriteLine("正常关闭。");
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine("失败：" + ex.Message);
            return 2;
        }
    }

    private static async Task<int> ScanAndDumpAsync(string[] args)
    {
        int seconds = args.Length > 0 && int.TryParse(args[0], out int s) ? s : 12;
        IReadOnlyList<BleDeviceInfo> devices = await BleScanner.ScanAsync(TimeSpan.FromSeconds(seconds));

        Console.WriteLine("扫描结束，共 " + devices.Count + " 个有名字的 BLE 设备：");
        foreach (BleDeviceInfo device in devices)
        {
            Console.WriteLine("  " + device.Display);
        }

        BleDeviceInfo target = devices.FirstOrDefault(d => d.Name.Contains("WHEELTEC", StringComparison.OrdinalIgnoreCase));
        if (target == null)
        {
            Console.WriteLine("没有 WHEELTEC 设备。");
            return 0;
        }

        Console.WriteLine();
        Console.WriteLine("=== " + target.Name + " 的 GATT 结构 ===");
        var probe = new GattDump();
        await probe.DumpAsync(target.Address);
        return 0;
    }
}
