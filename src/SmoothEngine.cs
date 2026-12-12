using System.Collections.Concurrent;
using System.Diagnostics;

namespace SilkyWheel;

/// <summary>
/// 平滑滚动的核心。
///
/// 运动模型：临界阻尼弹簧（SmoothDamp / critically damped spring）。
/// 每个滚轮事件只是把目标位置上移/下移一格，位置和速度按物理积分连续追踪目标：
/// - 单格滚动：速度从 0 平滑加速、再平滑减速到 0；
/// - 连续滚动：新事件不会把动画重置回 0，速度是连续叠加的；
/// - 总位移精确：位置最终吸附到目标，累计距离等于所有格子的和。
///
/// 线程与性能约束：
/// 1. 钩子线程调用 <see cref="Enqueue"/> 完全无锁（ConcurrentQueue + AutoResetEvent），
///    绝不与引擎线程竞争锁，保证鼠标指针零卡顿；
/// 2. 引擎线程按显示器刷新率（60~120Hz）节拍发送 SendInput，避免 240Hz 消息洪泛
///    拖垮目标窗口消息队列和 DWM 合成器；
/// 3. 无滚动动画时彻底休眠（0% CPU），并优先使用线程级高精度 WaitableTimer，
///    不常驻修改系统全局时钟分辨率（timeBeginPeriod）。
/// </summary>
public sealed class SmoothEngine
{
    private readonly struct WheelEvent
    {
        public readonly int Delta;
        public readonly bool Horizontal;
        public readonly double TimestampMs;
        public readonly int StepSizePx;

        public WheelEvent(int delta, bool horizontal, double timestampMs, int stepSizePx)
        {
            Delta = delta;
            Horizontal = horizontal;
            TimestampMs = timestampMs;
            StepSizePx = stepSizePx;
        }
    }

    private sealed class AxisState
    {
        public double Target;   // 目标位置（单位：120 = 一格）
        public double Pos;      // 当前理论位置
        public int Sent;        // 已注入的整数累计
        public double Vel;      // 当前速度（单位/秒）
        public double IdleMs = double.NegativeInfinity;  // 最近一次静止的时刻
        public double LastSendMs = double.NegativeInfinity;

        public bool IsSettled =>
            Math.Abs(Target - Pos) < 1.5 &&
            Math.Abs(Vel) < 45.0 &&
            (int)Math.Round(Target) == Sent;
    }

    private readonly AppSettings _cfg;
    private readonly ConcurrentQueue<WheelEvent> _pending = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly AxisState _v = new();
    private readonly AxisState _h = new();
    private readonly List<(double T, int Units, bool Horizontal)> _log = new();
    private readonly Func<int, bool, bool> _sender;
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private double _manualNow = -1;
    private double _lastNotchMs = -1e9;
    private double _accel = 1.0;
    private double _lastAdvanceMs = double.NaN;
    private int _consecutiveSendFailures;
    private Thread? _thread;
    private volatile bool _running;

    /// <summary>连续注入失败超过该次数后认为 SendInput 被系统拒绝，自动停用平滑。</summary>
    private const int MaxConsecutiveFailures = 20;

    public static readonly IntPtr SelfMarker = unchecked((IntPtr)(long)0x5C11A7C0DEADBEEF);

    private readonly int? _fixedRefreshHz;
    private double _lastMonitorCheckMs = double.NegativeInfinity;

    /// <summary>当前光标所在显示器的真实刷新率（Hz）。</summary>
    public int DisplayHz { get; private set; }

    /// <summary>VSync 分频系数（<=180Hz 为 1，240Hz/360Hz 等超高刷自动整数分频）。</summary>
    public int VSyncDivisor { get; private set; }

    /// <summary>目标帧率（Hz），严格匹配当前光标所在显示器的刷新率（或其整数分频）。</summary>
    public int RefreshHz { get; private set; }

    /// <summary>每帧间隔（毫秒）。</summary>
    public double FrameIntervalMs { get; private set; }

    /// <summary>仅在单步 1ms 自测模式下用于模拟帧间隔节流；真实运行由绝对时间片节拍控制，绝不误吞帧。</summary>
    private double MinSendIntervalMs => _manualNow >= 0 ? FrameIntervalMs * 0.85 : 0.0;

    public bool Enabled { get; set; } = true;

    /// <summary>是否记录调试发送日志（生产环境关闭以避免无谓写入）。</summary>
    public bool EnableLog { get; set; }

    /// <summary>SendInput 连续失败后置 false；钩子据此直接放行原始事件。</summary>
    public bool Healthy { get; private set; } = true;

    /// <summary>当前是否处于静止空闲状态。</summary>
    public bool IsIdle => _pending.IsEmpty && _v.IsSettled && _h.IsSettled;

    public SmoothEngine(AppSettings cfg, Func<int, bool, bool>? sender = null, int? refreshHz = null)
    {
        _cfg = cfg;
        _sender = sender ?? ((u, h) => Native.SendWheel(u, h, SelfMarker));
        _fixedRefreshHz = refreshHz;
        UpdateMonitorRefreshRate(force: true);
    }

    private void UpdateMonitorRefreshRate(bool force = false)
    {
        if (_fixedRefreshHz.HasValue)
        {
            ApplyRefreshHz(_fixedRefreshHz.Value);
            return;
        }
        double now = NowMs;
        if (!force && now - _lastMonitorCheckMs < 400.0) return;
        _lastMonitorCheckMs = now;
        ApplyRefreshHz(Native.GetCursorMonitorRefreshHz());
    }

    private void ApplyRefreshHz(int rawHz)
    {
        int hz = MathUtil.Clamp(rawHz, 30, 500);
        if (hz == DisplayHz && FrameIntervalMs > 0) return;
        DisplayHz = hz;
        VSyncDivisor = DisplayHz > 180 ? (int)Math.Ceiling(DisplayHz / 180.0) : 1;
        RefreshHz = Math.Max(30, DisplayHz / VSyncDivisor);
        FrameIntervalMs = 1000.0 / RefreshHz;
    }

    public IReadOnlyList<(double T, int Units, bool Horizontal)> SentLog => _log.ToArray();

    private double NowMs => _manualNow >= 0 ? _manualNow : _clock.Elapsed.TotalMilliseconds;

    public void Start()
    {
        if (_running) return;
        _running = true;
        _thread = new Thread(Loop)
        {
            IsBackground = true,
            Name = "silkywheel-engine",
            Priority = ThreadPriority.AboveNormal
        };
        _thread.Start();
    }

    public void Stop()
    {
        _running = false;
        _wake.Set();
        _thread?.Join(500);
        _thread = null;
    }

    private void Loop()
    {
        // 优先使用 Windows 10 1803+ 线程级高精度 WaitableTimer（不影响全局系统时钟中断）
        IntPtr hTimer = Native.CreateWaitableTimerExW(
            IntPtr.Zero, null,
            Native.CREATE_WAITABLE_TIMER_HIGH_RESOLUTION,
            Native.TIMER_ALL_ACCESS);
        bool useFallbackPeriod = false;

        double nextTickMs = double.NaN;

        try
        {
            while (_running)
            {
                // 空闲时彻底休眠（0% CPU），并立即归还 fallback 时钟精度
                if (IsIdle)
                {
                    if (useFallbackPeriod)
                    {
                        Native.timeEndPeriod(1);
                        useFallbackPeriod = false;
                    }
                    _lastAdvanceMs = double.NaN;
                    nextTickMs = double.NaN;
                    DiagTrace.FlushAsync(_cfg.BaseDir);
                    _wake.WaitOne();
                    if (!_running) break;
                    // 唤醒时立即刷新光标所在显示器的刷新率（支持 180Hz / 144Hz 双屏自动切换）
                    UpdateMonitorRefreshRate(force: true);
                }
                else
                {
                    UpdateMonitorRefreshRate(force: false);
                }

                // 仅在有动画且无高精度 WaitableTimer 时才临时申请 1ms 时钟精度
                if (hTimer == IntPtr.Zero && !useFallbackPeriod)
                {
                    Native.timeBeginPeriod(1);
                    useFallbackPeriod = true;
                }

                double now = NowMs;
                if (double.IsNaN(nextTickMs)) nextTickMs = now;

                Advance(now);

                if (IsIdle) continue;

                // 绝对时间片推进（无累积漂移），不依赖只锁主屏的 DwmFlush（避免 Windows 10 双屏混刷卡顿）
                nextTickMs += FrameIntervalMs;
                double after = NowMs;
                if (nextTickMs < after) nextTickMs = after + FrameIntervalMs * 0.5;

                double waitMs = nextTickMs - after;
                if (waitMs >= 0.4)
                {
                    if (hTimer != IntPtr.Zero)
                    {
                        long dueTime100Ns = -(long)(waitMs * 10_000.0);
                        if (Native.SetWaitableTimer(hTimer, ref dueTime100Ns, 0, IntPtr.Zero, IntPtr.Zero, false))
                            Native.WaitForSingleObject(hTimer, Native.INFINITE);
                        else
                            Thread.Sleep(Math.Max(1, (int)waitMs));
                    }
                    else
                    {
                        Thread.Sleep(Math.Max(1, (int)waitMs));
                    }
                }
            }
        }
        finally
        {
            if (useFallbackPeriod) Native.timeEndPeriod(1);
            if (hTimer != IntPtr.Zero) Native.CloseHandle(hTimer);
        }
    }

    /// <summary>
    /// 收到一格（可带符号）滚轮。horizontal 为横向；stepSizePx 可选（按应用覆盖步长）。
    /// 完全无锁（供 WH_MOUSE_LL 钩子回调调用，绝不阻塞输入链）。
    /// </summary>
    public void Enqueue(int wheelDelta, bool horizontal, int? stepSizePx = null)
    {
        if (!Enabled || !Healthy || _cfg.AnimationMs <= 0) return;
        _pending.Enqueue(new WheelEvent(wheelDelta, horizontal, NowMs, stepSizePx ?? _cfg.StepSizePx));
        _wake.Set();
    }

    private void DrainPending()
    {
        while (_pending.TryDequeue(out var ev))
        {
            double now = ev.TimestampMs;

            // 连续快速滚动 → 加速：间隔越小，倍数越接近上限
            if (_cfg.AccelerationMax > 1.0 && now - _lastNotchMs <= _cfg.AccelerationDeltaMs)
                _accel = Math.Min(_cfg.AccelerationMax, _accel + 0.4 * (_cfg.AccelerationMax - 1.0));
            else
                _accel = 1.0;
            _lastNotchMs = now;

            double units = ev.Delta * _accel * (ev.StepSizePx / 100.0);
            var ax = ev.Horizontal ? _h : _v;

            // 反向滚动：立刻放弃旧方向的残余目标和惯性，从当前位置丝滑转向新方向
            double remaining = ax.Target - ax.Pos;
            if (Math.Abs(remaining) > 0.5 && Math.Sign(remaining) != Math.Sign(units))
            {
                ax.Target = ax.Pos + units;
                ax.Vel = 0;
                ax.IdleMs = now;
                _accel = 1.0;
            }
            else
            {
                // 从静止开始新一次滚动时记录起点，用于“起步软化”
                if (Math.Abs(remaining) < 0.5 && Math.Abs(ax.Vel) < 1.0) ax.IdleMs = now;

                // 只改目标，速度和位置交给弹簧连续追踪 —— 这是“丝滑”的关键
                ax.Target += units;
            }
        }
    }

    /// <summary>推进一次（仅在引擎线程或单线程自测中调用）。</summary>
    internal void Advance(double nowMs)
    {
        DrainPending();

        double dt;
        if (double.IsNaN(_lastAdvanceMs)) dt = FrameIntervalMs / 1000.0;
        else dt = (nowMs - _lastAdvanceMs) / 1000.0;
        _lastAdvanceMs = nowMs;

        if (dt <= 0) return;
        if (dt > 0.25) dt = 0.25;

        int qv = Compute(_v, dt, false, nowMs);
        int qh = Compute(_h, dt, true, nowMs);

        if (qv != 0)
        {
            long ts = Stopwatch.GetTimestamp();
            bool ok = _sender(qv, false);
            if (_manualNow < 0) DiagTrace.RecordSend(qv, RefreshHz, dt * 1000.0, Stopwatch.GetTimestamp() - ts, ok, _v.Target, _v.Pos);
            if (ok) NoteSendOk();
            else OnSendFailed(_v);
        }
        if (qh != 0)
        {
            long ts = Stopwatch.GetTimestamp();
            bool ok = _sender(qh, true);
            if (_manualNow < 0) DiagTrace.RecordSend(qh, RefreshHz, dt * 1000.0, Stopwatch.GetTimestamp() - ts, ok, _h.Target, _h.Pos);
            if (ok) NoteSendOk();
            else OnSendFailed(_h);
        }
    }

    private int Compute(AxisState ax, double dt, bool horizontal, double nowMs)
    {
        if (ax.IsSettled) return 0;

        // 临界阻尼：ω 在 [5.0/T, 6.5/T]，确保动画时长与配置一致，不拖 200ms+ 龟速长尾
        double t = Math.Max(0.03, _cfg.AnimationMs / 1000.0);
        double omega = (6.5 - 1.5 * MathUtil.Clamp(_cfg.Easing, 0, 1)) / t;

        double remaining = ax.Target - ax.Pos;
        double speed = Math.Abs(ax.Vel);

        // 末尾速度低于 ~45 单位/秒且距目标 < 1.5 单位时干净收尾，避免最后 1 单位拖尾 60ms+
        if (Math.Abs(remaining) < 1.5 && speed < 45.0)
        {
            ax.Pos = ax.Target;
            ax.Vel = 0;
            ax.IdleMs = nowMs;
        }
        else
        {
            double oldPos = ax.Pos;
            double change = ax.Pos - ax.Target;
            double temp = (ax.Vel + omega * change) * dt;
            double decay = Math.Exp(-omega * dt);

            ax.Vel = (ax.Vel - omega * temp) * decay;
            ax.Pos = ax.Target + (change + temp) * decay;

            // 轻度起步软化（30ms 内从 45% 放开到 100%，既有柔和感又不造成起步 1px 顿挫）
            double dist = Math.Max(Math.Abs(ax.Target - ax.Sent), 120.0);
            double ramp = MathUtil.Clamp((nowMs - ax.IdleMs) / 30.0, 0.45, 1.0);
            double vCap = 1.8 * dist / t * ramp;
            if (Math.Abs(ax.Vel) > vCap)
            {
                ax.Vel = Math.Sign(ax.Vel) * vCap;
                ax.Pos = oldPos + ax.Vel * dt;
            }

            // 数值安全：永不越过目标
            if ((ax.Target - ax.Pos) * remaining < 0) ax.Pos = ax.Target;
        }

        int want = (int)Math.Round(ax.Pos);
        int targetInt = (int)Math.Round(ax.Target);
        int q = want - ax.Sent;

        int limit = targetInt - ax.Sent;
        if (q == 0 || limit == 0) return 0;
        // 绝不能在反向时把 q 强行赋值为 limit（那会导致整格瞬间跳变并使 Sent 与 Pos 永久脱节！）
        if (Math.Sign(q) != Math.Sign(limit)) return 0;
        if (Math.Abs(q) > Math.Abs(limit)) q = limit;
        if (q == 0) return 0;

        // 注入节流：同轴两次发送间隔按刷新率节拍控制，避免消息过碎
        if (nowMs - ax.LastSendMs < MinSendIntervalMs) return 0;

        ax.Sent += q;
        ax.LastSendMs = nowMs;
        if (EnableLog)
        {
            _log.Add((nowMs, q, horizontal));
            if (_log.Count > 4000) _log.RemoveRange(0, 2000);
        }
        return q;
    }

    private void OnSendFailed(AxisState ax)
    {
        // 目标窗口可能是管理员权限（UIPI 拒绝 SendInput）：直接清空本轮剩余动画回到空闲，
        // 避免无限重试卡死循环，也不要永久置 Healthy=false 导致切回普通窗口后失效。
        ax.Pos = ax.Target;
        ax.Sent = (int)Math.Round(ax.Target);
        ax.Vel = 0;
        Interlocked.Increment(ref _consecutiveSendFailures);
    }

    /// <summary>SendInput 成功后由调用方清零连续失败计数。</summary>
    internal void NoteSendOk() => Interlocked.Exchange(ref _consecutiveSendFailures, 0);

    /// <summary>缓动曲线（供 UI 预览/兼容）：1-(1-t)^p，p∈[1,3]。</summary>
    public static double Ease(double t, double easing)
    {
        t = MathUtil.Clamp(t, 0, 1);
        double p = 1.0 + 2.0 * MathUtil.Clamp(easing, 0, 1);
        return 1.0 - Math.Pow(1.0 - t, p);
    }

    /// <summary>自测用：切换到手动时钟。</summary>
    internal void UseManualClock(double ms) => _manualNow = ms;

    internal void DisposeForTest()
    {
        _v.Vel = 0;
        _h.Vel = 0;
    }
}
