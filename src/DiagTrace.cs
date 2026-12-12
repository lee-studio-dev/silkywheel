using System.Diagnostics;
using System.Text;

namespace SilkyWheel;

/// <summary>
/// 零分配、无锁环形诊断缓冲区：记录钩子收到的原始滚轮事件与引擎发送帧的精确时间线。
/// 绝不在钩子或滚动动画期间写盘，仅在引擎空闲或退出时由后台异步落盘到 %APPDATA%\SilkyWheel\trace.log。
/// </summary>
internal static class DiagTrace
{
    public enum Kind : byte
    {
        None = 0,
        Hook = 1,
        Send = 2,
    }

    public struct Entry
    {
        public Kind Kind;
        public long Tick;
        public int A;      // Hook: rawDelta | Send: q
        public int B;      // Hook: flags    | Send: hz
        public int C;      // Hook: cbUs     | Send: dtUs
        public int D;      // Hook: code     | Send: sendUs
        public int E;      // Hook: horiz    | Send: sendOk (1/0)
        public double F;   // Hook: 0        | Send: target
        public double G;   // Hook: 0        | Send: pos
    }

    // Hook decision codes
    public const int H_SWALLOW = 1;
    public const int H_INJECTED = 2;
    public const int H_SELF = 3;
    public const int H_CTRL = 4;
    public const int H_TOUCHPAD = 5;
    public const int H_DISABLED = 6;
    public const int H_APP_EXCL = 7;
    public const int H_ZERO = 8;

    private const int Capacity = 1024;
    private static readonly Entry[] Ring = new Entry[Capacity];
    private static long _seq;
    private static long _lastFlushedSeq;
    private static int _flushing;
    private static readonly long T0 = Stopwatch.GetTimestamp();

    /// <summary>默认关闭；仅传入 --trace 参数时启用，避免平时写盘。</summary>
    public static bool Enabled { get; set; }

    public static void RecordHook(int rawDelta, uint flags, long cbTicks, int code, bool horizontal)
    {
        if (!Enabled) return;
        long idx = Interlocked.Increment(ref _seq) - 1;
        ref var e = ref Ring[idx & (Capacity - 1)];
        e.Kind = Kind.Hook;
        e.Tick = Stopwatch.GetTimestamp();
        e.A = rawDelta;
        e.B = unchecked((int)flags);
        e.C = (int)(cbTicks * 1_000_000L / Stopwatch.Frequency);
        e.D = code;
        e.E = horizontal ? 1 : 0;
        e.F = 0;
        e.G = 0;
    }

    public static void RecordSend(int q, int hz, double dtMs, long sendTicks, bool ok, double target, double pos)
    {
        if (!Enabled) return;
        long idx = Interlocked.Increment(ref _seq) - 1;
        ref var e = ref Ring[idx & (Capacity - 1)];
        e.Kind = Kind.Send;
        e.Tick = Stopwatch.GetTimestamp();
        e.A = q;
        e.B = hz;
        e.C = (int)Math.Round(dtMs * 1000.0);
        e.D = (int)(sendTicks * 1_000_000L / Stopwatch.Frequency);
        e.E = ok ? 1 : 0;
        e.F = target;
        e.G = pos;
    }

    public static void FlushAsync(string baseDir)
    {
        if (!Enabled) return;
        long cur = Volatile.Read(ref _seq);
        if (cur == Volatile.Read(ref _lastFlushedSeq)) return;
        if (Interlocked.CompareExchange(ref _flushing, 1, 0) != 0) return;

        Task.Run(() =>
        {
            try
            {
                FlushSync(baseDir);
            }
            finally
            {
                Volatile.Write(ref _flushing, 0);
            }
        });
    }

    public static void FlushSync(string baseDir)
    {
        if (!Enabled) return;
        try
        {
            long end = Volatile.Read(ref _seq);
            if (end == 0) return;
            long start = Math.Max(0, end - Capacity);
            Volatile.Write(ref _lastFlushedSeq, end);

            var sb = new StringBuilder(32768);
            sb.AppendLine($"# SilkyWheel trace ({DateTime.Now:O}) totalEvents={end} showing={end - start}");
            for (long i = start; i < end; i++)
            {
                var e = Ring[i & (Capacity - 1)];
                double ms = (e.Tick - T0) * 1000.0 / Stopwatch.Frequency;
                if (e.Kind == Kind.Hook)
                {
                    string reason = e.D switch
                    {
                        H_SWALLOW => "SWALLOW",
                        H_INJECTED => "PASS_INJ",
                        H_SELF => "PASS_SELF",
                        H_CTRL => "PASS_CTRL",
                        H_TOUCHPAD => "PASS_TPAD",
                        H_DISABLED => "PASS_DIS",
                        H_APP_EXCL => "PASS_APP",
                        H_ZERO => "PASS_ZERO",
                        _ => "OTHER"
                    };
                    sb.AppendLine($"{ms,10:F2}ms HOOK  delta={e.A,5} flags=0x{e.B:X} horiz={e.E} cb={e.C,4}us => {reason}");
                }
                else if (e.Kind == Kind.Send)
                {
                    sb.AppendLine($"{ms,10:F2}ms SEND  q={e.A,4} hz={e.B,3} dt={e.C / 1000.0,6:F2}ms send={e.D,4}us ok={e.E} tgt={e.F:F1} pos={e.G:F1}");
                }
            }

            Directory.CreateDirectory(baseDir);
            File.WriteAllText(Path.Combine(baseDir, "trace.log"), sb.ToString());
        }
        catch
        {
            // 诊断日志失败不影响主流程
        }
    }
}
