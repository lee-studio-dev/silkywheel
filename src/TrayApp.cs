using Microsoft.Win32;

namespace SilkyWheel;

/// <summary>托盘宿主：钩子 → 引擎 → 配置/菜单。</summary>
public sealed class TrayApp : ApplicationContext
{
    private readonly AppSettings _s;
    private readonly SmoothEngine _engine;
    private readonly MouseHook _hook;
    private readonly NotifyIcon _tray;
    private readonly ToolStripMenuItem _enableItem;
    private readonly ToolStripMenuItem _reverseItem;
    private readonly ToolStripMenuItem _startupItem;
    private readonly ToolStripMenuItem _horizontalItem;
    private readonly ToolStripMenuItem _excludeItem;
    private readonly HotkeyWindow _hotkey;
    private string? _menuTargetProc;

    private readonly System.Windows.Forms.Timer _watchdog = new() { Interval = 2000 };
    private long _lastSlow;
    private bool _autoPaused;

    public TrayApp()
    {
        _s = AppSettings.Load();
        _engine = new SmoothEngine(_s);
        _hook = new MouseHook(SmoothEngine.SelfMarker)
        {
            OnWheel = HandleWheel,
            ShiftToHorizontal = () => _s.ShiftKeyHorizontal
        };

        _engine.Start();
        ProcInfo.Start(_s.NeedsHoverProcessInfo);
        bool hookOk = !_s.Enabled || _hook.Start();

        _hotkey = new HotkeyWindow(OnGlobalHotkey);
        bool hotkeyOk = _hotkey.Apply(_s.HotkeyToggle);

        _watchdog.Tick += (_, _) => CheckHookHealth();
        _watchdog.Start();
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

        var menu = new ContextMenuStrip { ShowImageMargin = false };

        _enableItem = new ToolStripMenuItem("启用平滑滚动") { Checked = _s.Enabled };
        _enableItem.Click += (_, _) =>
        {
            SetEnabled(!_s.Enabled);
            _s.Save();
        };
        menu.Items.Add(_enableItem);

        _horizontalItem = new ToolStripMenuItem("横向平滑（Shift+滚轮）") { Checked = _s.HorizontalSmoothing };
        _horizontalItem.Click += (_, _) =>
        {
            _s.HorizontalSmoothing = !_s.HorizontalSmoothing;
            _horizontalItem.Checked = _s.HorizontalSmoothing;
            _s.Save();
        };
        menu.Items.Add(_horizontalItem);

        _reverseItem = new ToolStripMenuItem("反向滚动") { Checked = _s.ReverseDirection };
        _reverseItem.Click += (_, _) =>
        {
            _s.ReverseDirection = !_s.ReverseDirection;
            _reverseItem.Checked = _s.ReverseDirection;
            _s.Save();
        };
        menu.Items.Add(_reverseItem);

        _startupItem = new ToolStripMenuItem("开机启动") { Checked = _s.StartWithWindows };
        _startupItem.Click += (_, _) =>
        {
            _s.StartWithWindows = !_s.StartWithWindows;
            _startupItem.Checked = _s.StartWithWindows;
            Autostart.Apply(_s.StartWithWindows);
            _s.Save();
        };
        menu.Items.Add(_startupItem);

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("平滑设置…", null, (_, _) => OpenSettings());
        _excludeItem = new ToolStripMenuItem("排除当前程序");
        _excludeItem.Click += (_, _) => ExcludeMenuTarget();
        menu.Items.Add(_excludeItem);
        menu.Opening += (_, _) => UpdateExcludeMenuItem();
        menu.Items.Add("打开配置目录", null, (_, _) =>
        {
            try { Directory.CreateDirectory(_s.BaseDir); System.Diagnostics.Process.Start("explorer.exe", _s.BaseDir); }
            catch { }
        });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出", null, (_, _) => Quit());

        _tray = new NotifyIcon
        {
            Icon = AppIcon.Create(),
            Text = "SilkyWheel 平滑滚动",
            ContextMenuStrip = menu,
            Visible = true
        };
        _tray.DoubleClick += (_, _) => OpenSettings();

        if (!hookOk)
        {
            _tray.ShowBalloonTip(4000, "SilkyWheel",
                "鼠标钩子安装失败：平滑滚动不可用（可能被安全软件阻止）。",
                ToolTipIcon.Warning);
        }
        else if (!hotkeyOk && !string.IsNullOrEmpty(_s.HotkeyToggle))
        {
            _tray.ShowBalloonTip(3500, "SilkyWheel",
                $"全局快捷键 {_s.HotkeyToggle} 注册失败（可能已被其他程序占用），可在设置中更换。",
                ToolTipIcon.Warning);
        }
    }

    private void OnGlobalHotkey()
    {
        SetEnabled(!_s.Enabled);
        _s.Save();
        _tray.ShowBalloonTip(1200, "SilkyWheel",
            _s.Enabled ? "已启用平滑滚动。" : "已暂停平滑滚动。",
            ToolTipIcon.Info);
    }

    private void SetEnabled(bool enabled)
    {
        _s.Enabled = enabled;
        _enableItem.Checked = enabled;
        if (enabled)
        {
            _autoPaused = false;
            if (!_hook.IsRunning) _hook.Start();
        }
        else
        {
            // 暂停时彻底卸载鼠标钩子，对系统输入链零干扰
            if (_hook.IsRunning) _hook.Stop();
        }
    }

    private bool HandleWheel(int delta, bool horizontal, string? hoverProc)
    {
        if (!_s.Enabled || !_engine.Healthy) return false;
        if (horizontal && !_s.HorizontalSmoothing) return false;

        // 触控板：精度触控板发的是非 120 倍数的细增量，交给系统自己滚
        if (_s.IgnoreTouchpad && Math.Abs(delta) % (int)Native.WHEEL_DELTA != 0) return false;

        // 只查后台缓存的进程名，零锁零阻塞
        if (hoverProc != null && _s.IsAppDisabled(hoverProc)) return false;

        int d = _s.ReverseDirection ? -delta : delta;
        int stepPx = _s.GetStepSizePx(hoverProc);
        _engine.Enqueue(d, horizontal, stepPx);
        return true;
    }

    private void OpenSettings()
    {
        using var f = new SettingsForm(_s);
        if (f.ShowDialog() == DialogResult.OK)
        {
            _s.CopyFrom(f.Result);
            _s.Save();
            SetEnabled(_s.Enabled);
            ProcInfo.SetActive(_s.NeedsHoverProcessInfo);
            _horizontalItem.Checked = _s.HorizontalSmoothing;
            _reverseItem.Checked = _s.ReverseDirection;
            _startupItem.Checked = _s.StartWithWindows;
            Autostart.Apply(_s.StartWithWindows);
            if (!_hotkey.Apply(_s.HotkeyToggle) && !string.IsNullOrEmpty(_s.HotkeyToggle))
            {
                _tray.ShowBalloonTip(3500, "SilkyWheel",
                    $"全局快捷键 {_s.HotkeyToggle} 已被其他程序占用，请换一个组合键。",
                    ToolTipIcon.Warning);
            }
        }
    }

    private void UpdateExcludeMenuItem()
    {
        _menuTargetProc = ProcInfo.FindTopUserApp();
        if (string.IsNullOrEmpty(_menuTargetProc))
        {
            _excludeItem.Text = "排除当前程序（无可用窗口）";
            _excludeItem.Enabled = false;
            return;
        }

        string exe = _menuTargetProc + ".exe";
        _excludeItem.Enabled = true;
        _excludeItem.Text = _s.IsAppDisabled(_menuTargetProc)
            ? $"恢复 {exe} 的平滑滚动"
            : $"对 {exe} 关闭平滑滚动";
    }

    private void ExcludeMenuTarget()
    {
        string? proc = _menuTargetProc ?? ProcInfo.FindTopUserApp();
        if (proc == null || proc.Length == 0 || proc.Equals("SilkyWheel", StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show("取不到可用的前台程序名。", "SilkyWheel", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        string exe = proc + ".exe";
        if (_s.IsAppDisabled(proc))
        {
            _s.DisabledApps.RemoveAll(a => a.Equals(proc, StringComparison.OrdinalIgnoreCase) ||
                                           a.Equals(exe, StringComparison.OrdinalIgnoreCase));
            _tray.ShowBalloonTip(1500, "SilkyWheel", $"已恢复对 {exe} 的平滑滚动。", ToolTipIcon.Info);
        }
        else
        {
            _s.DisabledApps.Add(exe);
            _tray.ShowBalloonTip(1500, "SilkyWheel", $"已对 {exe} 关闭平滑滚动。", ToolTipIcon.Info);
        }
        _s.Normalize();
        ProcInfo.SetActive(_s.NeedsHoverProcessInfo);
        _s.Save();
    }

    /// <summary>看门狗：钩子回调一旦出现明显卡顿，自动暂停平滑并留日志。</summary>
    private void CheckHookHealth()
    {
        long slow = Interlocked.Read(ref MouseHook.SlowCallbackCount);
        long maxTenthMs = Interlocked.Read(ref MouseHook.MaxCallbackTenthMs);
        if (slow == _lastSlow) return;

        long added = slow - _lastSlow;
        _lastSlow = slow;
        WriteDiag($"slow callbacks +{added} (total {slow}), worst {maxTenthMs / 10.0:0.0} ms");

        if (_autoPaused) return;
        _autoPaused = true;
        SetEnabled(false);
        _s.Save();
        _tray.ShowBalloonTip(6000, "SilkyWheel",
            "检测到鼠标输入被阻塞，已自动暂停平滑滚动（继续使用可直接还原）。\n" +
            "可以在托盘菜单里重新勾选「启用平滑滚动」。", ToolTipIcon.Warning);
    }

    private void WriteDiag(string line)
    {
        string text = $"{DateTime.Now:O} {line}{Environment.NewLine}";
        Task.Run(() =>
        {
            try
            {
                Directory.CreateDirectory(_s.BaseDir);
                string path = Path.Combine(_s.BaseDir, "diag.log");
                var info = new FileInfo(path);
                if (info.Exists && info.Length > 64 * 1024) File.Delete(path);
                File.AppendAllText(path, text);
            }
            catch
            {
                // 诊断日志失败不影响使用
            }
        });
    }

    private static void OnDisplaySettingsChanged(object? sender, EventArgs e) => Native.ClearMonitorHzCache();

    private void Quit()
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _hotkey.Dispose();
        _watchdog.Stop();
        _engine.Stop();
        _hook.Stop();
        ProcInfo.Stop();
        DiagTrace.FlushSync(_s.BaseDir);
        _s.Save();
        _tray.Visible = false;
        _tray.Dispose();
        ExitThread();
    }
}

/// <summary>开机启动（HKCU\...\Run）。</summary>
internal static class Autostart
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Value = "SilkyWheel";

    public static void Apply(bool enable)
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(Key, writable: true) ?? Registry.CurrentUser.CreateSubKey(Key);
            if (enable) k.SetValue(Value, $"\"{Application.ExecutablePath}\"");
            else k.DeleteValue(Value, throwOnMissingValue: false);
        }
        catch
        {
            // 注册表被策略锁定时忽略
        }
    }
}

/// <summary>程序图标：运行时画一个滚轮。</summary>
internal static class AppIcon
{
    public static Icon Create()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var pen = new Pen(Color.FromArgb(70, 130, 240), 3f);
            g.DrawEllipse(pen, 4f, 4f, 24f, 24f);
            g.DrawLine(pen, 16f, 7f, 16f, 17f);
            g.DrawLine(pen, 16f, 17f, 22f, 21f);
            using var b = new SolidBrush(Color.FromArgb(70, 130, 240));
            g.FillEllipse(b, 13f, 14f, 6f, 6f);
        }
        IntPtr h = bmp.GetHicon();
        using var tmp = Icon.FromHandle(h);
        var icon = (Icon)tmp.Clone();
        Native.DestroyIcon(h);
        return icon;
    }
}

/// <summary>隐藏消息窗口：通过 Win32 RegisterHotKey 监听全局开关快捷键，零键盘钩子开销。</summary>
internal sealed class HotkeyWindow : NativeWindow, IDisposable
{
    private const int HotkeyId = 0x517C;
    private readonly Action _onPressed;
    private bool _registered;

    public HotkeyWindow(Action onPressed)
    {
        _onPressed = onPressed;
        CreateHandle(new CreateParams());
    }

    public bool Apply(string? hotkeyText)
    {
        Unregister();
        if (string.IsNullOrWhiteSpace(hotkeyText)) return true;
        if (!HotkeySpec.TryParse(hotkeyText, out uint mods, out uint vk, out _)) return false;

        _registered = Native.RegisterHotKey(Handle, HotkeyId, mods | Native.MOD_NOREPEAT, vk);
        return _registered;
    }

    private void Unregister()
    {
        if (!_registered) return;
        Native.UnregisterHotKey(Handle, HotkeyId);
        _registered = false;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_HOTKEY && m.WParam.ToInt32() == HotkeyId)
        {
            _onPressed();
            return;
        }
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        Unregister();
        if (Handle != IntPtr.Zero) DestroyHandle();
    }
}