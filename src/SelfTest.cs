using System.Runtime.InteropServices;
using System.Text;

namespace SilkyWheel;

/// <summary>
/// 无界面自检：验证引擎数学、配置读写、钩子安装、SendInput 可用性。
/// 结果写到 %TEMP%\silkywheel-selftest.txt，退出码 0 = 全部通过。
/// </summary>
internal static class SelfTest
{
    private static int _fail;
    private static readonly StringBuilder Log = new();

    public static int Run()
    {
        Log.AppendLine("SilkyWheel selftest");
        Log.AppendLine($"os={Environment.OSVersion} arch={RuntimeInformation.ProcessArchitecture}");
        Log.AppendLine($"time={DateTime.Now:O}");
        Log.AppendLine();

        try
        {
            TestEasing();
            TestInputLayout();
            TestSingleNotch();
            TestContinuity();
            TestNegative();
            TestDirectionReversal();
            TestAcceleration();
            TestStepScale();
            TestInstantMode();
            TestConfigRoundtrip();
            TestDisabledAppsMatch();
            TestHotkeyAndAppStepOverrides();
            TestIdleAndRefreshRate();
            TestSettingsFormBuilds();
            TestHookAndSendInput();
        }
        catch (Exception ex)
        {
            _fail++;
            Log.AppendLine("[FAIL] unhandled: " + ex);
        }

        Log.AppendLine();
        Log.AppendLine(_fail == 0 ? "RESULT: ALL PASS" : $"RESULT: {_fail} FAILURE(S)");

        string path = Path.Combine(Path.GetTempPath(), "silkywheel-selftest.txt");
        try { File.WriteAllText(path, Log.ToString(), Encoding.UTF8); } catch { }
        Console.Write(Log.ToString());
        return _fail == 0 ? 0 : 1;
    }

    private static void Check(string name, bool ok, string? detail = null)
    {
        if (!ok) _fail++;
        Log.AppendLine($"[{(ok ? "PASS" : "FAIL")}] {name} {detail}");
    }

    private static (SmoothEngine Engine, List<int> Sent) NewEngine(AppSettings cfg)
    {
        var sent = new List<int>();
        var engine = new SmoothEngine(cfg, (u, _) => { sent.Add(u); return true; });
        engine.UseManualClock(0);
        return (engine, sent);
    }

    private static void RunTo(SmoothEngine engine, double fromMs, double toMs)
    {
        for (double ms = fromMs; ms <= toMs; ms += 1)
        {
            engine.UseManualClock(ms);
            engine.Advance(ms);
        }
    }

    private static void TestEasing()
    {
        foreach (double e in new[] { 0.0, 0.5, 1.0 })
        {
            bool ends = Math.Abs(SmoothEngine.Ease(0, e)) < 1e-9 && Math.Abs(SmoothEngine.Ease(1, e) - 1) < 1e-9;
            double prev = -1;
            bool mono = true;
            for (int i = 0; i <= 100; i++)
            {
                double v = SmoothEngine.Ease(i / 100.0, e);
                if (v + 1e-12 < prev) mono = false;
                prev = v;
            }
            Check($"ease endpoints (easing={e:0.0})", ends);
            Check($"ease monotonic (easing={e:0.0})", mono);
        }
    }

    private static void TestInputLayout()
    {
        int size = Marshal.SizeOf<Native.INPUT>();
        Check("INPUT struct size", size == 40, $"size={size}");
    }

    private static void TestSingleNotch()
    {
        var cfg = new AppSettings { AnimationMs = 60, Easing = 0, AccelerationMax = 1, StepSizePx = 100 };
        var (e, sent) = NewEngine(cfg);
        e.Enqueue(120, false);
        RunTo(e, 1, 400);

        Check("single notch total", Math.Abs(sent.Sum() - 120) <= 1, $"total={sent.Sum()}");
        Check("single notch splits", sent.Count >= 4, $"count={sent.Count}");
        Check("single notch direction", sent.All(v => v > 0));
        Check("single notch max step", sent.All(v => Math.Abs(v) <= 90), $"max={sent.Max()}");
    }

    private static void TestContinuity()
    {
        var cfg = new AppSettings { AnimationMs = 80, Easing = 0.5, AccelerationMax = 1, StepSizePx = 100 };
        var (e, sent) = NewEngine(cfg);
        e.Enqueue(120, false);
        RunTo(e, 1, 30);
        e.Enqueue(120, false);
        RunTo(e, 31, 400);

        int sum = 0;
        foreach (var v in sent) { sum += v; }
        Check("continued notches total", Math.Abs(sum - 240) <= 2, $"total={sum}");
        Check("continued notches no backtrack", sent.All(v => v >= 0));
    }

    private static void TestNegative()
    {
        var cfg = new AppSettings { AnimationMs = 50, Easing = 0.3, AccelerationMax = 1, StepSizePx = 100 };
        var (e, sent) = NewEngine(cfg);
        e.Enqueue(-120, false);
        RunTo(e, 1, 400);
        Check("negative direction total", Math.Abs(sent.Sum() + 120) <= 1, $"total={sent.Sum()}");
        Check("negative direction units", sent.All(v => v <= 0));
    }

    private static void TestDirectionReversal()
    {
        var cfg = new AppSettings { AnimationMs = 300, Easing = 0.65, AccelerationMax = 2.5, StepSizePx = 75 };
        var (e, sent) = NewEngine(cfg);
        // 向下连滚 3 格，中途立刻反向向上滚 3 格，验证每帧步长平滑、绝不出现单帧 60+ 跳变
        e.UseManualClock(0); e.Enqueue(-120, false);
        RunTo(e, 1, 80);
        e.UseManualClock(80); e.Enqueue(-120, false);
        RunTo(e, 81, 160);
        int beforeRev = sent.Count;
        e.UseManualClock(160); e.Enqueue(120, false);
        RunTo(e, 161, 200);
        e.UseManualClock(200); e.Enqueue(120, false);
        RunTo(e, 201, 240);
        e.UseManualClock(240); e.Enqueue(120, false);
        RunTo(e, 241, 800);

        var revSteps = sent.Skip(beforeRev).ToList();
        int maxRevStep = revSteps.Count > 0 ? revSteps.Max(Math.Abs) : 0;
        Check("reversal splits smoothly", revSteps.Count >= 10, $"count={revSteps.Count}");
        Check("reversal no single-frame jump", maxRevStep <= 25, $"max={maxRevStep}");
        Check("reversal settles idle", e.IsIdle);
    }

    private static void TestAcceleration()
    {
        var cfg = new AppSettings
        {
            AnimationMs = 60,
            Easing = 0,
            AccelerationDeltaMs = 50,
            AccelerationMax = 2.5,
            StepSizePx = 100
        };
        var (e, sent) = NewEngine(cfg);
        for (int i = 0; i < 6; i++)
        {
            double t = i * 5.0;
            e.UseManualClock(t);
            e.Enqueue(120, false);
        }
        RunTo(e, 30, 800);
        int total = sent.Sum();
        Check("acceleration boosts distance", total > 720, $"total={total} (plain=720)");
    }

    private static void TestStepScale()
    {
        var cfg = new AppSettings { AnimationMs = 50, Easing = 0, AccelerationMax = 1, StepSizePx = 200 };
        var (e, sent) = NewEngine(cfg);
        e.Enqueue(120, false);
        RunTo(e, 1, 400);
        Check("step size 200px doubles", Math.Abs(sent.Sum() - 240) <= 2, $"total={sent.Sum()}");
    }

    private static void TestInstantMode()
    {
        var cfg = new AppSettings { AnimationMs = 0 };
        var (e, sent) = NewEngine(cfg);
        e.Enqueue(120, false);
        RunTo(e, 1, 20);
        Check("animation 0 = pass-through", sent.Count == 0, $"sent={sent.Sum()}");
    }

    private static void TestConfigRoundtrip()
    {
        string dir = Path.Combine(AppContext.BaseDirectory, "selftest-cfg");
        Directory.CreateDirectory(dir);
        Log.AppendLine($"[info] cfgdir={dir} exists={Directory.Exists(dir)}");
        // 写权限探测：临时目录 / 程序目录（沙箱环境可能只允许其一）
        bool dirOk = TryWrite(Path.Combine(dir, "probe.txt"));
        Log.AppendLine($"[info] writable: appdir={dirOk}");

        var a = new AppSettings
        {
            BaseDir = dir,
            StepSizePx = 140,
            AnimationMs = 300,
            Easing = 0.75,
            AccelerationMax = 3.2,
            DisabledApps = { "game.exe", "vlc.exe" }
        };
        a.Save();

        string file = Path.Combine(dir, "settings.json");
        Check("config file written", File.Exists(file), $"file={file}");
        if (File.Exists(file))
        {
            var json = File.ReadAllText(file);
            Check("config content", json.Contains("140") && json.Contains("game.exe"));
        }
    }

    private static bool TryWrite(string path)
    {
        try { File.WriteAllText(path, "x"); return File.Exists(path); }
        catch { return false; }
    }

    private static void TestDisabledAppsMatch()
    {
        var def = new AppSettings();
        Check("default excludes Snipaste", def.IsAppDisabled("Snipaste") && def.IsAppDisabled("Snipaste.exe"));
        Check("normalize plain", AppSettings.NormalizeAppName("Snipaste") == "Snipaste.exe");
        Check("normalize path", AppSettings.NormalizeAppName("\"C:\\Tools\\Snipaste\\Snipaste.exe\"") == "Snipaste.exe");

        var cfg = new AppSettings { DisabledApps = { "chrome.exe", "notepad" } };
        Check("disabled match without .exe", cfg.IsAppDisabled("chrome"));
        Check("disabled match with .exe", cfg.IsAppDisabled("Chrome.exe"));
        Check("disabled match plain entry", cfg.IsAppDisabled("notepad.exe"));
        Check("disabled non-match", !cfg.IsAppDisabled("firefox"));

        var running = ProcInfo.GetRunningApps();
        Check("enumerate running apps", running != null);
    }

    private static void TestHotkeyAndAppStepOverrides()
    {
        Check("hotkey parse Ctrl+Alt+S", HotkeySpec.TryParse("ctrl + alt + s", out uint m1, out uint k1, out string n1)
            && m1 == (Native.MOD_CONTROL | Native.MOD_ALT) && k1 == 'S' && n1 == "Ctrl+Alt+S");
        Check("hotkey parse Shift+F9", HotkeySpec.TryParse("Shift+F9", out _, out _, out string n2) && n2 == "Shift+F9");
        Check("hotkey reject no modifier", !HotkeySpec.TryParse("S", out _, out _, out _));

        var cfg = new AppSettings
        {
            StepSizePx = 75,
            AppStepOverrides = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["chrome"] = 150, ["code.exe"] = 50 }
        };
        cfg.Normalize();
        Check("per-app step match without .exe", cfg.GetStepSizePx("chrome") == 150);
        Check("per-app step match with .exe", cfg.GetStepSizePx("CODE.EXE") == 50);
        Check("per-app step fallback default", cfg.GetStepSizePx("notepad") == 75);

        var (e, sent) = NewEngine(new AppSettings { AnimationMs = 50, Easing = 0, AccelerationMax = 1, StepSizePx = 75 });
        e.Enqueue(120, false, stepSizePx: 200);
        RunTo(e, 1, 400);
        Check("engine respects per-app step override", Math.Abs(sent.Sum() - 240) <= 2, $"total={sent.Sum()}");
    }

    private static void TestIdleAndRefreshRate()
    {
        int hz = Native.GetDisplayRefreshHz();
        Check("display refresh rate sane", hz >= 30 && hz <= 500, $"hz={hz}");

        var cfg = new AppSettings { AnimationMs = 60, Easing = 0, AccelerationMax = 1, StepSizePx = 100 };
        var (e, _) = NewEngine(cfg);
        Check("engine starts idle", e.IsIdle);
        e.Enqueue(120, false);
        Check("engine active after enqueue", !e.IsIdle);
        RunTo(e, 1, 400);
        Check("engine returns idle after settle", e.IsIdle);
    }

    private static void TestSettingsFormBuilds()
    {
        try
        {
            using var f = new SettingsForm(new AppSettings());
            f.CreateControl();
            Check("settings form builds", f.Controls.Count > 0, $"controls={f.Controls.Count}");
        }
        catch (Exception ex)
        {
            Check("settings form builds", false, ex.GetType().Name + ": " + ex.Message);
        }
    }

    private static void TestHookAndSendInput()
    {
        using var hook = new MouseHook(SmoothEngine.SelfMarker);
        bool started = hook.Start();
        Check("hook install", started);
        Check("hook running", hook.IsRunning);
        hook.Stop();
        Check("hook dispose", !hook.IsRunning);

        bool injected = Native.SendWheel(0, false, SmoothEngine.SelfMarker);
        int err = Marshal.GetLastWin32Error();
        Check("SendInput accepted", injected, $"err={err}");
    }
}