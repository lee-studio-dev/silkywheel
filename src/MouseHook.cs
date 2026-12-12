using System.Collections.Concurrent;
using System.Diagnostics;

namespace SilkyWheel;

/// <summary>
/// 全局低级鼠标钩子（WH_MOUSE_LL）。
///
/// 关键约束：LowLevelMouseProc 是在系统输入链上同步执行的，回调里任何阻塞
/// 或锁竞争都会让整条鼠标输入队列卡住（表现为鼠标指针卡顿）。因此回调里只允许：
/// unsafe 直接读结构体、字段判断、无锁入队 —— 绝不做 WindowFromPoint、
/// 进程查询、SendInput、lock 等待、托管分配或文件 I/O。
/// </summary>
public sealed class MouseHook : IDisposable
{
    private readonly Native.HookProc _proc;       // 字段持有，防止被 GC 回收
    private readonly IntPtr _selfMarker;          // 自己注入的事件带的 dwExtraInfo
    private Thread? _thread;
    private volatile IntPtr _hook;
    private volatile uint _tid;
    private volatile bool _running;

    /// <summary>回调耗时超过该值（毫秒）计为一次“慢回调”。</summary>
    public const int SlowCallbackMs = 120;

    /// <summary>慢回调累计次数（只增，供看门狗读取）。</summary>
    public static long SlowCallbackCount;

    /// <summary>观察到的最坏回调耗时（十分之一毫秒，即 0.1ms）。</summary>
    public static long MaxCallbackTenthMs;

    /// <summary>(delta, horizontal, 缓存的悬停进程名) =&gt; true 表示吞掉这条事件。</summary>
    public Func<int, bool, string?, bool>? OnWheel;

    /// <summary>是否允许 Shift+滚轮 转为横向滚动。</summary>
    public Func<bool>? ShiftToHorizontal;

    public MouseHook(IntPtr selfMarker)
    {
        _selfMarker = selfMarker;
        _proc = HookProc;
    }

    public bool IsRunning => _running && _hook != IntPtr.Zero;

    public bool Start()
    {
        if (_running) return _hook != IntPtr.Zero;
        _tid = 0;
        _hook = IntPtr.Zero;
        _running = true;

        using var ready = new ManualResetEventSlim(false);
        _thread = new Thread(() => Pump(ready))
        {
            IsBackground = true,
            Name = "silkywheel-hook",
            Priority = ThreadPriority.Highest
        };
        _thread.Start();
        ready.Wait(1000);
        return _hook != IntPtr.Zero;
    }

    public void Stop()
    {
        if (!_running) return;
        _running = false;
        uint tid = _tid;
        if (tid != 0) Native.PostThreadMessageW(tid, Native.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        _thread?.Join(500);
        _thread = null;
        _tid = 0;
    }

    private void Pump(ManualResetEventSlim ready)
    {
        _tid = Native.GetCurrentThreadId();
        _hook = Native.SetWindowsHookExW(Native.WH_MOUSE_LL, _proc, IntPtr.Zero, 0);
        ready.Set();
        if (_hook == IntPtr.Zero)
        {
            _running = false;
            return;
        }

        while (Native.GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            Native.TranslateMessage(ref msg);
            Native.DispatchMessageW(ref msg);
        }

        var h = _hook;
        _hook = IntPtr.Zero;
        if (h != IntPtr.Zero) Native.UnhookWindowsHookEx(h);
    }

    private unsafe IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode < 0 || _hook == IntPtr.Zero)
            return Native.CallNextHookEx(_hook, nCode, wParam, lParam);

        int msg = wParam.ToInt32();
        if (msg != Native.WM_MOUSEWHEEL && msg != Native.WM_MOUSEHWHEEL)
            return Native.CallNextHookEx(_hook, nCode, wParam, lParam);

        long t0 = Stopwatch.GetTimestamp();
        try
        {
            // 零分配、零封送直接读结构体
            var info = *(Native.MSLLHOOKSTRUCT*)lParam;

            // 放行：自己/别的工具注入的事件
            if (info.dwExtraInfo == _selfMarker)
            {
                DiagTrace.RecordHook((int)(short)((info.mouseData >> 16) & 0xFFFF), info.flags, Stopwatch.GetTimestamp() - t0, DiagTrace.H_SELF, msg == Native.WM_MOUSEHWHEEL);
                return Native.CallNextHookEx(_hook, nCode, wParam, lParam);
            }
            if ((info.flags & (Native.LLMHF_INJECTED | Native.LLMHF_LOWER_IL_INJECTED)) != 0)
            {
                DiagTrace.RecordHook((int)(short)((info.mouseData >> 16) & 0xFFFF), info.flags, Stopwatch.GetTimestamp() - t0, DiagTrace.H_INJECTED, msg == Native.WM_MOUSEHWHEEL);
                return Native.CallNextHookEx(_hook, nCode, wParam, lParam);
            }

            int raw = (int)(short)((info.mouseData >> 16) & 0xFFFF);
            if (raw == 0)
            {
                DiagTrace.RecordHook(0, info.flags, Stopwatch.GetTimestamp() - t0, DiagTrace.H_ZERO, msg == Native.WM_MOUSEHWHEEL);
                return Native.CallNextHookEx(_hook, nCode, wParam, lParam);
            }

            bool horizontal = msg == Native.WM_MOUSEHWHEEL;

            // Ctrl+滚轮是缩放等快捷键，不接管
            if (!horizontal && Native.IsKeyDown(Native.VK_CONTROL))
            {
                DiagTrace.RecordHook(raw, info.flags, Stopwatch.GetTimestamp() - t0, DiagTrace.H_CTRL, horizontal);
                return Native.CallNextHookEx(_hook, nCode, wParam, lParam);
            }

            // Shift+滚轮转横向（遵循配置）
            if (!horizontal && (ShiftToHorizontal?.Invoke() ?? true) && Native.IsKeyDown(Native.VK_SHIFT))
                horizontal = true;

            // 直接读取后台线程缓存的进程名（单个 volatile 读，零锁、零阻塞）
            string? hoverProc = ProcInfo.HoverProcessName;

            bool swallow;
            try { swallow = OnWheel?.Invoke(raw, horizontal, hoverProc) ?? false; }
            catch { swallow = false; }

            DiagTrace.RecordHook(raw, info.flags, Stopwatch.GetTimestamp() - t0, swallow ? DiagTrace.H_SWALLOW : DiagTrace.H_DISABLED, horizontal);
            return swallow ? (IntPtr)1 : Native.CallNextHookEx(_hook, nCode, wParam, lParam);
        }
        finally
        {
            long tenthMs = (Stopwatch.GetTimestamp() - t0) * 10000L / Stopwatch.Frequency;
            long cur = Interlocked.Read(ref MaxCallbackTenthMs);
            if (tenthMs > cur) Interlocked.Exchange(ref MaxCallbackTenthMs, tenthMs);
            if (tenthMs > SlowCallbackMs * 10L) Interlocked.Increment(ref SlowCallbackCount);
        }
    }

    public void Dispose() => Stop();
}

/// <summary>
/// 悬停窗口 → 进程名的按需后台解析器。
/// - 当排除列表为空时完全休眠（0 CPU、不调用 WindowFromPoint）；
/// - 当排除列表非空时，每 150ms 在后台线程更新悬停窗口对应的进程名，按 PID 缓存；
/// - 使用 Win32 OpenProcess + QueryFullProcessImageNameW + CloseHandle，零句柄泄漏。
/// </summary>
internal static class ProcInfo
{
    private static readonly ConcurrentDictionary<uint, string> PidCache = new();
    private static readonly ManualResetEventSlim ActiveGate = new(false);
    private static volatile string? _hoverProcessName;
    private static volatile bool _running;
    private static volatile bool _active;
    private static Thread? _worker;

    /// <summary>当前光标下窗口的进程名（不含 .exe），未启用或未知时为 null。</summary>
    public static string? HoverProcessName => _active ? _hoverProcessName : null;

    public static void Start(bool active)
    {
        SetActive(active);
        if (_running) return;
        _running = true;
        _worker = new Thread(Loop) { IsBackground = true, Name = "silkywheel-procinfo", Priority = ThreadPriority.BelowNormal };
        _worker.Start();
    }

    /// <summary>启用/暂停后台轮询（排除列表为空时应设为 false 以彻底零开销）。</summary>
    public static void SetActive(bool active)
    {
        _active = active;
        if (active)
        {
            ActiveGate.Set();
        }
        else
        {
            ActiveGate.Reset();
            _hoverProcessName = null;
        }
    }

    public static void Stop()
    {
        _running = false;
        ActiveGate.Set();
        _worker?.Join(300);
        _worker = null;
    }

    /// <summary>同步解析（仅在 UI 线程的“排除当前程序 / 添加当前前台程序”里用）。</summary>
    public static string ResolveBlocking(IntPtr hwnd) => ResolveWindow(hwnd) ?? "";

    private static void Loop()
    {
        while (_running)
        {
            if (!_active)
            {
                ActiveGate.Wait();
                if (!_running) break;
            }

            try
            {
                if (Native.GetCursorPos(out var pt))
                {
                    IntPtr hover = Native.WindowFromPoint(pt);
                    _hoverProcessName = ResolveWindow(hover);
                }

                if (PidCache.Count > 256) PidCache.Clear();
            }
            catch
            {
                // 后台解析失败不影响主流程
            }

            Thread.Sleep(100);
        }
    }

    private static string? ResolveWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return null;

        // 先取实际悬停窗口（子窗口）的 PID：普通程序与顶层 PID 相同；
        // UWP/商店应用里子窗口才是真实应用进程，顶层是 ApplicationFrameHost。
        string? name = ResolvePidOf(hwnd);
        if (name != null && name.Length > 0 && !name.Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase))
            return name;

        IntPtr root = Native.GetAncestor(hwnd, Native.GA_ROOT);
        if (root != IntPtr.Zero && root != hwnd)
        {
            string? rootName = ResolvePidOf(root);
            if (!string.IsNullOrEmpty(rootName)) return rootName;
        }
        return name;
    }

    private static string? ResolvePidOf(IntPtr hwnd)
    {
        Native.GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0) return null;
        if (PidCache.TryGetValue(pid, out var cached)) return cached;
        string resolved = Native.QueryProcessName(pid) ?? "";
        PidCache[pid] = resolved;
        return resolved;
    }

    private static readonly HashSet<string> ShellClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "NotifyIconOverflowWindow",
        "Progman", "WorkerW", "DV2ControlHost", "TopLevelWindowForOverflowXamlIsland"
    };

    private static readonly HashSet<string> IgnoredProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "SilkyWheel", "ApplicationFrameHost", "TextInputHost",
        "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost",
        "LockApp", "SystemSettingsBroker"
    };

    private static string GetClassName(IntPtr hwnd)
    {
        char[] buf = new char[128];
        int len = Native.GetClassNameW(hwnd, buf, buf.Length);
        return len > 0 ? new string(buf, 0, len) : "";
    }

    private static string GetWindowTitle(IntPtr hwnd)
    {
        int len = Native.GetWindowTextLengthW(hwnd);
        if (len <= 0) return "";
        char[] buf = new char[Math.Min(len + 1, 256)];
        int got = Native.GetWindowTextW(hwnd, buf, buf.Length);
        return got > 0 ? new string(buf, 0, got).Trim() : "";
    }

    /// <summary>按 Z 序从顶向下找最近一个真实用户程序（自动跳过任务栏/托盘/桌面和本程序）。</summary>
    public static string? FindTopUserApp()
    {
        IntPtr h = Native.GetTopWindow(IntPtr.Zero);
        int guard = 0;
        while (h != IntPtr.Zero && guard++ < 512)
        {
            if (Native.IsWindowVisible(h))
            {
                string cls = GetClassName(h);
                if (!ShellClasses.Contains(cls))
                {
                    string? proc = ResolveWindow(h);
                    if (proc != null && proc.Length > 0 && !IgnoredProcesses.Contains(proc))
                    {
                        string title = GetWindowTitle(h);
                        // 跳过无标题的隐藏工具窗口（如托盘辅助窗），但允许 Snipaste 这类无标题贴图窗口
                        if (title.Length > 0 || proc.Equals("Snipaste", StringComparison.OrdinalIgnoreCase))
                            return proc;
                    }
                }
            }
            h = Native.GetWindow(h, Native.GW_HWNDNEXT);
        }
        return null;
    }

    /// <summary>枚举当前所有带可见窗口的用户程序，供设置页“从运行中程序选择”弹窗使用。</summary>
    public static List<(string ExeName, string Title)> GetRunningApps()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Native.EnumWindows((h, _) =>
        {
            if (!Native.IsWindowVisible(h)) return true;
            string cls = GetClassName(h);
            if (ShellClasses.Contains(cls)) return true;

            string title = GetWindowTitle(h);
            string? proc = ResolveWindow(h);
            if (proc == null || proc.Length == 0 || IgnoredProcesses.Contains(proc)) return true;
            if (title.Length == 0 && !proc.Equals("Snipaste", StringComparison.OrdinalIgnoreCase)) return true;

            string exe = proc + ".exe";
            if (!map.ContainsKey(exe)) map[exe] = title.Length > 0 ? title : proc;
            return true;
        }, IntPtr.Zero);

        return map.Select(kv => (kv.Key, kv.Value))
                  .OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
                  .ToList();
    }
}
