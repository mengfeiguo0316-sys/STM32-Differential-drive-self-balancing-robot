using System.IO;
using System.Windows.Forms;

namespace BalanceCar.PidTuner;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        Application.ThreadException += (_, args) => ShowFatal(args.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, args) => ShowFatal(args.ExceptionObject as Exception);

        try
        {
            Application.Run(new MainForm());
        }
        catch (Exception ex)
        {
            ShowFatal(ex);
        }
    }

    /// <summary>崩溃时先落盘再弹窗：现场没有调试器时，日志是唯一线索。</summary>
    private static void ShowFatal(Exception ex)
    {
        string text = ex == null ? "未知错误" : ex.ToString();
        string logPath = string.Empty;

        try
        {
            string directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "BalanceCar.PidTuner");
            Directory.CreateDirectory(directory);
            logPath = Path.Combine(directory, "crash.log");
            File.AppendAllText(
                logPath,
                "==== " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ====" + Environment.NewLine +
                text + Environment.NewLine + Environment.NewLine);
        }
        catch (Exception)
        {
        }

        MessageBox.Show(
            text + (logPath.Length > 0 ? Environment.NewLine + Environment.NewLine + "已写入：" + logPath : string.Empty),
            "BalanceCar.PidTuner 未处理的异常",
            MessageBoxButtons.OK,
            MessageBoxIcon.Error);
    }
}
