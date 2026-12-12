using System.Diagnostics;
using System.Reflection;

namespace SilkyWheelSetup;

internal static class Program
{
    public const string AppName = "SilkyWheel 平滑滚动";
    public const string Version = "1.0.0";

    [STAThread]
    private static int Main(string[] args)
    {
        bool silent = args.Any(a => a.Equals("/S", StringComparison.OrdinalIgnoreCase) ||
                                    a.Equals("--silent", StringComparison.OrdinalIgnoreCase));
        string? dirArg = args.FirstOrDefault(a => a.StartsWith("/INSTALLDIR=", StringComparison.OrdinalIgnoreCase))?.Substring(12);
        string initialDir = string.IsNullOrWhiteSpace(dirArg) ? DefaultInstallDir() : dirArg!.Trim('"');

        if (silent)
        {
            var opts = new InstallOptions
            {
                TargetDir = initialDir,
                CreateStartMenuShortcut = true,
                CreateDesktopShortcut = false,
                StartWithWindows = false,
                LaunchAfterInstall = false
            };
            try
            {
                new Installer(opts).Run(out _);
                return 0;
            }
            catch (Exception ex)
            {
                WriteLog(ex.ToString());
                return 1;
            }
        }

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new SetupForm(initialDir));
        return 0;
    }

    public static void WriteLog(string text)
    {
        foreach (var p in new[]
                 {
                     Path.Combine(Path.GetDirectoryName(Application.ExecutablePath) ?? ".", "setup-error.txt"),
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SilkyWheel-setup-error.txt")
                 })
        {
            try { File.WriteAllText(p, text); return; } catch { }
        }
    }

    public static string DefaultInstallDir() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Programs", "SilkyWheel");
}

internal sealed class InstallOptions
{
    public string TargetDir { get; set; } = Program.DefaultInstallDir();
    public bool CreateStartMenuShortcut { get; set; } = true;
    public bool CreateDesktopShortcut { get; set; } = false;
    public bool StartWithWindows { get; set; } = false;
    public bool LaunchAfterInstall { get; set; } = true;
}

/// <summary>真正的安装动作：严格安装到用户选定的目录，绝不静默改写路径。</summary>
internal sealed class Installer
{
    private readonly InstallOptions _opts;
    public string TargetDir => _opts.TargetDir;
    public string ExePath => Path.Combine(TargetDir, "SilkyWheel.exe");

    public Installer(InstallOptions opts) => _opts = opts;

    public void Run(out string log)
    {
        var sb = new List<string>();
        string dir = TargetDir.Trim();
        if (string.IsNullOrWhiteSpace(dir))
            throw new IOException("请先选择一个有效的安装目录。");

        // 1) 检查用户指定目录是否可写（不偷偷切换到别的目录）
        try
        {
            Directory.CreateDirectory(dir);
            string probe = Path.Combine(dir, ".write-probe");
            File.WriteAllText(probe, "probe");
            File.Delete(probe);
        }
        catch (Exception ex)
        {
            throw new IOException(
                $"无法写入选定的安装目录：\n  {dir}\n\n原因：{ex.Message}\n\n请点「浏览…」换一个当前用户可写的目录。", ex);
        }

        // 2) 仅结束正在运行的旧版 SilkyWheel 实例以便覆盖文件
        foreach (var p in Process.GetProcessesByName("SilkyWheel"))
        {
            try { p.Kill(); p.WaitForExit(3000); sb.Add("已结束正在运行的 SilkyWheel.exe"); }
            catch { }
        }

        // 3) 释放主程序
        string exe = ExePath;
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("SilkyWheel.exe"))
        {
            if (stream == null) throw new InvalidOperationException("安装包内缺少 SilkyWheel.exe");
            using var fs = new FileStream(exe, FileMode.Create, FileAccess.Write);
            stream.CopyTo(fs);
        }
        sb.Add("已写入 " + exe);

        // 4) 按用户勾选创建快捷方式
        if (_opts.CreateStartMenuShortcut)
        {
            string startMenu = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string lnkStart = Path.Combine(startMenu, @"Microsoft\Windows\Start Menu\Programs", Program.AppName + ".lnk");
            try { ShellLink.Create(lnkStart, exe, dir); sb.Add("已创建开始菜单快捷方式"); }
            catch (Exception ex) { sb.Add("开始菜单快捷方式创建失败：" + ex.Message); }
        }

        if (_opts.CreateDesktopShortcut)
        {
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            try { ShellLink.Create(Path.Combine(desktop, Program.AppName + ".lnk"), exe, dir); sb.Add("已创建桌面快捷方式"); }
            catch (Exception ex) { sb.Add("桌面快捷方式创建失败：" + ex.Message); }
        }

        // 5) 按用户勾选配置开机自启
        try
        {
            using var runKey = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Run", writable: true)
                ?? Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
            if (_opts.StartWithWindows)
            {
                runKey.SetValue("SilkyWheel", $"\"{exe}\"");
                sb.Add("已启用开机自启");
            }
            else
            {
                runKey.DeleteValue("SilkyWheel", throwOnMissingValue: false);
            }
        }
        catch
        {
            // 忽略注册表策略限制
        }

        // 6) 登记“应用和功能”卸载项
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Uninstall\SilkyWheel");
            key.SetValue("DisplayName", Program.AppName);
            key.SetValue("DisplayVersion", Program.Version);
            key.SetValue("Publisher", "SilkyWheel");
            key.SetValue("InstallLocation", dir);
            key.SetValue("DisplayIcon", exe);
            key.SetValue("UninstallString", $"\"{exe}\" --uninstall");
            key.SetValue("NoModify", 1, Microsoft.Win32.RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, Microsoft.Win32.RegistryValueKind.DWord);
            key.SetValue("EstimatedSize", 1024, Microsoft.Win32.RegistryValueKind.DWord);
            sb.Add("已登记卸载信息");
        }
        catch (Exception ex)
        {
            sb.Add("卸载登记失败：" + ex.Message);
        }

        // 7) 按用户勾选启动程序
        if (_opts.LaunchAfterInstall)
        {
            try { Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = dir }); }
            catch { }
        }

        log = string.Join(Environment.NewLine, sb);
    }
}

internal static class ShellLink
{
    public static void Create(string lnkPath, string targetExe, string workDir)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(lnkPath)!);
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        dynamic lnk = shell.CreateShortcut(lnkPath);
        lnk.TargetPath = targetExe;
        lnk.WorkingDirectory = workDir;
        lnk.IconLocation = targetExe + ",0";
        lnk.Description = Program.AppName;
        lnk.Save();
    }
}

internal sealed class SetupForm : Form
{
    private readonly TextBox _pathBox;
    private readonly Button _browse;
    private readonly CheckBox _chkStartMenu;
    private readonly CheckBox _chkDesktop;
    private readonly CheckBox _chkAutostart;
    private readonly CheckBox _chkLaunch;
    private readonly ProgressBar _bar;
    private readonly Label _status;
    private readonly Button _installBtn;
    private readonly Button _cancelBtn;

    private bool _installing;
    private bool _installed;

    public SetupForm(string initialDir)
    {
        Text = "SilkyWheel 安装向导";
        Font = new Font("Microsoft YaHei UI", 9f);
        ClientSize = new Size(560, 380);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;

        var title = new Label
        {
            Text = $"安装 {Program.AppName}  v{Program.Version}",
            Font = new Font("Microsoft YaHei UI", 14f, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(24, 20)
        };
        var subtitle = new Label
        {
            Text = "请选择安装位置和附加选项，点击「开始安装」后才会写入文件。",
            ForeColor = Color.DimGray,
            AutoSize = true,
            Location = new Point(26, 52)
        };

        var lblPath = new Label
        {
            Text = "安装位置：",
            AutoSize = true,
            Location = new Point(26, 86)
        };
        _pathBox = new TextBox
        {
            Text = initialDir,
            Location = new Point(26, 108),
            Width = 412
        };
        _browse = new Button
        {
            Text = "浏览…",
            Width = 86,
            Height = 26,
            Location = new Point(446, 106)
        };
        _browse.Click += (_, _) => BrowseDir();

        var gbOpts = new GroupBox
        {
            Text = "安装选项",
            Location = new Point(26, 146),
            Size = new Size(506, 102)
        };
        _chkStartMenu = new CheckBox { Text = "创建开始菜单快捷方式", Checked = true, AutoSize = true, Location = new Point(16, 26) };
        _chkDesktop = new CheckBox { Text = "创建桌面快捷方式", Checked = false, AutoSize = true, Location = new Point(250, 26) };
        _chkAutostart = new CheckBox { Text = "开机自动启动", Checked = false, AutoSize = true, Location = new Point(16, 60) };
        _chkLaunch = new CheckBox { Text = "安装完成后立即启动 SilkyWheel", Checked = true, AutoSize = true, Location = new Point(250, 60) };
        gbOpts.Controls.AddRange(new Control[] { _chkStartMenu, _chkDesktop, _chkAutostart, _chkLaunch });

        _bar = new ProgressBar
        {
            Style = ProgressBarStyle.Continuous,
            Location = new Point(26, 262),
            Width = 506,
            Height = 16,
            Visible = false
        };
        _status = new Label
        {
            Text = "本程序以当前用户身份安装，无需管理员权限，可随时在系统「应用和功能」中卸载。",
            ForeColor = Color.DimGray,
            AutoSize = false,
            Size = new Size(506, 38),
            Location = new Point(26, 284)
        };

        _installBtn = new Button
        {
            Text = "开始安装",
            Width = 96,
            Height = 30,
            Location = new Point(340, 332)
        };
        _cancelBtn = new Button
        {
            Text = "取消",
            Width = 88,
            Height = 30,
            Location = new Point(444, 332)
        };

        _installBtn.Click += (_, _) => BeginInstall();
        _cancelBtn.Click += (_, _) => Close();

        Controls.AddRange(new Control[]
        {
            title, subtitle, lblPath, _pathBox, _browse,
            gbOpts, _bar, _status, _installBtn, _cancelBtn
        });

        AcceptButton = _installBtn;
        CancelButton = _cancelBtn;

        FormClosing += (_, e) =>
        {
            if (_installing) e.Cancel = true;
        };
    }

    private void BrowseDir()
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = "选择 SilkyWheel 的安装文件夹",
            SelectedPath = _pathBox.Text
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        string chosen = dlg.SelectedPath.TrimEnd('\\', '/');
        if (!chosen.EndsWith("SilkyWheel", StringComparison.OrdinalIgnoreCase))
            chosen = Path.Combine(chosen, "SilkyWheel");
        _pathBox.Text = chosen;
    }

    private void SetInputsEnabled(bool enabled)
    {
        _pathBox.Enabled = enabled;
        _browse.Enabled = enabled;
        _chkStartMenu.Enabled = enabled;
        _chkDesktop.Enabled = enabled;
        _chkAutostart.Enabled = enabled;
        _chkLaunch.Enabled = enabled;
        _installBtn.Enabled = enabled;
    }

    private void BeginInstall()
    {
        if (_installing || _installed) return;

        var opts = new InstallOptions
        {
            TargetDir = _pathBox.Text.Trim(),
            CreateStartMenuShortcut = _chkStartMenu.Checked,
            CreateDesktopShortcut = _chkDesktop.Checked,
            StartWithWindows = _chkAutostart.Checked,
            LaunchAfterInstall = _chkLaunch.Checked
        };

        if (string.IsNullOrWhiteSpace(opts.TargetDir))
        {
            MessageBox.Show(this, "请先输入或选择安装目录。", "SilkyWheel 安装向导", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        _installing = true;
        SetInputsEnabled(false);
        _cancelBtn.Enabled = false;
        _bar.Visible = true;
        _bar.Style = ProgressBarStyle.Marquee;
        _status.ForeColor = SystemColors.ControlText;
        _status.Text = "正在安装到 " + opts.TargetDir + " …";

        var installer = new Installer(opts);
        Task.Run(() =>
        {
            try
            {
                installer.Run(out _);
                BeginInvoke(() =>
                {
                    _installing = false;
                    _installed = true;
                    _bar.Style = ProgressBarStyle.Continuous;
                    _bar.Value = 100;
                    _status.ForeColor = Color.DarkGreen;
                    _status.Text = "安装完成！" + (opts.LaunchAfterInstall ? " SilkyWheel 已启动到托盘。" : "") +
                                   "\n安装位置：" + installer.TargetDir;
                    _installBtn.Visible = false;
                    _cancelBtn.Text = "完成";
                    _cancelBtn.Enabled = true;
                    AcceptButton = _cancelBtn;
                });
            }
            catch (Exception ex)
            {
                Program.WriteLog(ex.ToString());
                BeginInvoke(() =>
                {
                    _installing = false;
                    _bar.Style = ProgressBarStyle.Continuous;
                    _bar.Value = 0;
                    _bar.Visible = false;
                    _status.ForeColor = Color.Firebrick;
                    _status.Text = "安装失败：" + ex.Message.Split('\n')[0];
                    SetInputsEnabled(true);
                    _cancelBtn.Enabled = true;
                    MessageBox.Show(this, ex.Message, "安装失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                });
            }
        });
    }
}
