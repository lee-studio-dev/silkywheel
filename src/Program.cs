using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SilkyWheel;

public static class Program
{
    private const string MutexName = "Local\\SilkyWheel.SingleInstance";

    [STAThread]
    public static int Main(string[] args)
    {
        foreach (var a in args)
        {
            if (a.Equals("--selftest", StringComparison.OrdinalIgnoreCase)) return SelfTest.Run();
            if (a.Equals("--uninstall", StringComparison.OrdinalIgnoreCase)) return Uninstaller.Run();
            if (a.Equals("--trace", StringComparison.OrdinalIgnoreCase)) DiagTrace.Enabled = true;
        }

        using var mutex = new Mutex(initiallyOwned: true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            MessageBox.Show("SilkyWheel 已在运行，请查看任务栏托盘图标。", "SilkyWheel",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 0;
        }

        // 低延迟 GC：避免 Gen2 回收的长时间停顿拖慢钩子回调（钩子卡顿会冻结鼠标）
        System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency;

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => ShowError(e.Exception);

        using var app = new TrayApp();
        Application.Run(app);

        GC.KeepAlive(mutex);
        return 0;
    }

    private static void ShowError(Exception ex)
    {
        try
        {
            MessageBox.Show("SilkyWheel 遇到未处理的错误：\n\n" + ex.Message, "SilkyWheel",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        catch
        {
            // 用户正关掉提示框
        }
    }
}

/// <summary>卸载：清理自启动、快捷方式、卸载登记项，并延时删除程序目录。</summary>
internal static class Uninstaller
{
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\SilkyWheel";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static int Run()
    {
        string dir = Path.GetDirectoryName(Application.ExecutablePath) ?? "";

        var answer = MessageBox.Show(
            "确定卸载 SilkyWheel 平滑滚动吗？\n\n程序目录：" + dir,
            "卸载 SilkyWheel", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer != DialogResult.Yes) return 1;

        try
        {
            using (var run = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey, writable: true))
                run?.DeleteValue("SilkyWheel", throwOnMissingValue: false);
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false);
        }
        catch
        {
            // 注册表项可能不存在
        }

        string? startMenu = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        TryDelete(Path.Combine(startMenu, @"Microsoft\Windows\Start Menu\Programs", "SilkyWheel 平滑滚动.lnk"));
        TryDelete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "SilkyWheel 平滑滚动.lnk"));

        // 自身文件被占用，交给 cmd 延时删除
        try
        {
            var psi = new ProcessStartInfo("cmd.exe", $"/c timeout /t 2 /nobreak >nul & rmdir /s /q \"{dir}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            Process.Start(psi);
        }
        catch
        {
            MessageBox.Show("请手动删除程序目录：" + dir, "SilkyWheel");
        }

        return 0;
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}