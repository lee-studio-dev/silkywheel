using System.Text;
using System.Web.Script.Serialization;

namespace SilkyWheel;

internal static class MathUtil
{
    public static int Clamp(int v, int min, int max) => v < min ? min : (v > max ? max : v);
    public static double Clamp(double v, double min, double max) => v < min ? min : (v > max ? max : v);
    public static decimal Clamp(decimal v, decimal min, decimal max) => v < min ? min : (v > max ? max : v);
}

/// <summary>配置，持久化到 %APPDATA%\SilkyWheel\settings.json。</summary>
public sealed class AppSettings
{
    public bool Enabled { get; set; } = true;

    /// <summary>一格滚轮的位移（像素，100 ≈ 系统默认 3 行；默认 75 ≈ 3/4 格）。</summary>
    public int StepSizePx { get; set; } = 75;

    /// <summary>配置格式版本，用于一次性迁移旧配置。</summary>
    public int SettingsVersion { get; set; }

    /// <summary>一格滚轮平滑动画时长（毫秒）。0 = 不插值、直接透传。</summary>
    public int AnimationMs { get; set; } = 300;

    /// <summary>缓动强度 0..1：0 = 线性，1 = 强减速。</summary>
    public double Easing { get; set; } = 0.65;

    /// <summary>连续两格间隔小于该值（毫秒）时计入加速。</summary>
    public int AccelerationDeltaMs { get; set; } = 45;

    /// <summary>加速上限倍数。</summary>
    public double AccelerationMax { get; set; } = 2.5;

    public bool HorizontalSmoothing { get; set; } = true;
    public bool ShiftKeyHorizontal { get; set; } = true;
    public bool ReverseDirection { get; set; }
    public bool IgnoreTouchpad { get; set; } = true;
    public bool StartWithWindows { get; set; }

    /// <summary>默认内置排除的程序（如 Snipaste 贴图缩放需要精确按格步进）。</summary>
    public static readonly string[] DefaultDisabledApps = { "Snipaste.exe" };

    /// <summary>不平滑的进程名（含 .exe，匹配时忽略大小写与后缀）。</summary>
    public List<string> DisabledApps { get; set; } = new(DefaultDisabledApps);

    /// <summary>按应用自定义滚动距离（像素/格），键为进程名（如 chrome.exe），值范围 20..400。</summary>
    public Dictionary<string, int> AppStepOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>全局开关快捷键（如 "Ctrl+Alt+S"），为空表示不启用。</summary>
    public string? HotkeyToggle { get; set; }

    private (string NameNoExe, int StepPx)[] _overrideCache = Array.Empty<(string, int)>();

    [ScriptIgnore]
    public string BaseDir { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SilkyWheel");

    private const string FileName = "settings.json";
    public const int CurrentVersion = 2;

    public static AppSettings Load()
    {
        var s = new AppSettings();
        bool existed = false;
        bool hasVersion = false;
        try
        {
            var path = Path.Combine(s.BaseDir, FileName);
            if (File.Exists(path))
            {
                existed = true;
                var text = File.ReadAllText(path, Encoding.UTF8);
                hasVersion = text.IndexOf("\"SettingsVersion\"", StringComparison.Ordinal) >= 0;
                var loaded = new JavaScriptSerializer().Deserialize<AppSettings>(text);
                if (loaded != null) s = loaded;
            }
        }
        catch
        {
            // 配置损坏时用默认值继续跑
        }
        s.Normalize();

        bool dirty = false;
        if (existed && !hasVersion)
        {
            // v1 之前的老配置：把每格位移缩到 3/4（用户已调到更短的不再缩）
            if (s.StepSizePx >= 100) s.StepSizePx = (int)Math.Round(s.StepSizePx * 0.75);
            dirty = true;
        }
        if (existed && s.SettingsVersion < 2)
        {
            // v2 迁移：为老配置一次性内置默认排除列表（如 Snipaste.exe）
            foreach (var app in DefaultDisabledApps)
            {
                if (!s.IsAppDisabled(app)) s.DisabledApps.Add(app);
            }
            dirty = true;
        }

        s.SettingsVersion = CurrentVersion;
        if (dirty) s.Save();
        return s;
    }

    public void Normalize()
    {
        if (string.IsNullOrWhiteSpace(BaseDir))
            BaseDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SilkyWheel");
        StepSizePx = MathUtil.Clamp(StepSizePx, 20, 400);
        AnimationMs = MathUtil.Clamp(AnimationMs, 0, 1000);
        Easing = MathUtil.Clamp(Easing, 0, 1);
        AccelerationDeltaMs = MathUtil.Clamp(AccelerationDeltaMs, 0, 500);
        AccelerationMax = MathUtil.Clamp(AccelerationMax, 1, 6);
        DisabledApps ??= new List<string>();
        var dedup = new List<string>(DisabledApps.Count);
        foreach (var raw in DisabledApps)
        {
            string? norm = NormalizeAppName(raw);
            if (norm == null) continue;
            bool exists = false;
            for (int i = 0; i < dedup.Count; i++)
            {
                if (string.Equals(dedup[i], norm, StringComparison.OrdinalIgnoreCase))
                {
                    exists = true;
                    break;
                }
            }
            if (!exists) dedup.Add(norm);
        }
        DisabledApps = dedup;

        AppStepOverrides ??= new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var cleanOverrides = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in AppStepOverrides)
        {
            string? norm = NormalizeAppName(kv.Key);
            if (norm == null) continue;
            cleanOverrides[norm] = MathUtil.Clamp(kv.Value, 20, 400);
        }
        AppStepOverrides = cleanOverrides;
        _overrideCache = cleanOverrides
            .Select(kv => (StripExe(kv.Key), kv.Value))
            .ToArray();

        if (!string.IsNullOrWhiteSpace(HotkeyToggle))
        {
            HotkeyToggle = HotkeySpec.TryParse(HotkeyToggle, out _, out _, out var normKey) ? normKey : null;
        }
        else
        {
            HotkeyToggle = null;
        }
    }

    /// <summary>规范化用户输入的进程名或路径，统一输出为 xxx.exe（无效返回 null）。</summary>
    public static string? NormalizeAppName(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        string s = input!.Trim().Trim('"');
        if (s.IndexOf('\\') >= 0 || s.IndexOf('/') >= 0) s = Path.GetFileName(s);
        s = s.Trim();
        if (s.Length == 0) return null;
        if (!s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s += ".exe";
        return s;
    }

    public AppSettings Clone()
    {
        var c = (AppSettings)MemberwiseClone();
        c.DisabledApps = new List<string>(DisabledApps);
        c.AppStepOverrides = new Dictionary<string, int>(AppStepOverrides, StringComparer.OrdinalIgnoreCase);
        c.Normalize();
        return c;
    }

    public void CopyFrom(AppSettings o)
    {
        Enabled = o.Enabled;
        StepSizePx = o.StepSizePx;
        AnimationMs = o.AnimationMs;
        Easing = o.Easing;
        AccelerationDeltaMs = o.AccelerationDeltaMs;
        AccelerationMax = o.AccelerationMax;
        HorizontalSmoothing = o.HorizontalSmoothing;
        ShiftKeyHorizontal = o.ShiftKeyHorizontal;
        ReverseDirection = o.ReverseDirection;
        IgnoreTouchpad = o.IgnoreTouchpad;
        StartWithWindows = o.StartWithWindows;
        DisabledApps = new List<string>(o.DisabledApps);
        AppStepOverrides = new Dictionary<string, int>(o.AppStepOverrides, StringComparer.OrdinalIgnoreCase);
        HotkeyToggle = o.HotkeyToggle;
        Normalize();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(BaseDir);
            string raw = new JavaScriptSerializer().Serialize(this);
            File.WriteAllText(Path.Combine(BaseDir, FileName), PrettyPrintJson(raw), Encoding.UTF8);
        }
        catch (Exception ex)
        {
            try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "silkywheel-save-error.txt"), ex.ToString()); } catch { }
        }
    }

    public bool IsAppDisabled(string? processName)
    {
        if (string.IsNullOrEmpty(processName) || DisabledApps.Count == 0) return false;
        string name = StripExe(processName!);
        for (int i = 0; i < DisabledApps.Count; i++)
        {
            var a = DisabledApps[i];
            if (!string.IsNullOrEmpty(a) && string.Equals(name, StripExe(a), StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    /// <summary>查询某进程的滚动步长；未配置自定义值时返回全局 StepSizePx。</summary>
    public int GetStepSizePx(string? processName)
    {
        var cache = _overrideCache;
        if (cache.Length == 0 || string.IsNullOrEmpty(processName)) return StepSizePx;
        string name = StripExe(processName!);
        for (int i = 0; i < cache.Length; i++)
        {
            if (string.Equals(name, cache[i].NameNoExe, StringComparison.OrdinalIgnoreCase))
                return cache[i].StepPx;
        }
        return StepSizePx;
    }

    /// <summary>是否需要后台悬停进程识别（排除列表或按应用步长任一非空即需要）。</summary>
    [ScriptIgnore]
    public bool NeedsHoverProcessInfo => DisabledApps.Count > 0 || AppStepOverrides.Count > 0;

    private static string StripExe(string s) =>
        s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? s.Substring(0, s.Length - 4) : s;

    private static string PrettyPrintJson(string json)
    {
        var sb = new StringBuilder(json.Length + 64);
        int indent = 0;
        bool inString = false;
        bool escape = false;
        foreach (char ch in json)
        {
            if (inString)
            {
                sb.Append(ch);
                if (escape) escape = false;
                else if (ch == '\\') escape = true;
                else if (ch == '"') inString = false;
                continue;
            }
            switch (ch)
            {
                case '"':
                    inString = true;
                    sb.Append(ch);
                    break;
                case '{':
                case '[':
                    sb.Append(ch).AppendLine().Append(' ', ++indent * 2);
                    break;
                case '}':
                case ']':
                    sb.AppendLine().Append(' ', Math.Max(0, --indent) * 2).Append(ch);
                    break;
                case ',':
                    sb.Append(ch).AppendLine().Append(' ', indent * 2);
                    break;
                case ':':
                    sb.Append(": ");
                    break;
                default:
                    if (!char.IsWhiteSpace(ch)) sb.Append(ch);
                    break;
            }
        }
        return sb.ToString();
    }
}

/// <summary>全局快捷键字符串解析与格式化（如 "Ctrl+Alt+S"）。</summary>
internal static class HotkeySpec
{
    public static bool TryParse(string? text, out uint modifiers, out uint vk, out string normalized)
    {
        modifiers = 0;
        vk = 0;
        normalized = "";
        if (string.IsNullOrWhiteSpace(text)) return false;

        string[] parts = text!.Split(new[] { '+' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return false;

        string? keyName = null;
        foreach (var rawPart in parts)
        {
            string raw = rawPart.Trim();
            if (raw.Length == 0) continue;
            if (raw.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) || raw.Equals("Control", StringComparison.OrdinalIgnoreCase))
                modifiers |= Native.MOD_CONTROL;
            else if (raw.Equals("Alt", StringComparison.OrdinalIgnoreCase))
                modifiers |= Native.MOD_ALT;
            else if (raw.Equals("Shift", StringComparison.OrdinalIgnoreCase))
                modifiers |= Native.MOD_SHIFT;
            else if (raw.Equals("Win", StringComparison.OrdinalIgnoreCase))
                modifiers |= Native.MOD_WIN;
            else if (keyName == null && TryParseKey(raw, out vk, out keyName))
                { }
            else
                return false;
        }

        if (modifiers == 0 || vk == 0 || keyName == null) return false;
        normalized = Format(modifiers, keyName);
        return true;
    }

    public static bool TryFromKeyEvent(KeyEventArgs e, out string formatted)
    {
        formatted = "";
        uint mods = 0;
        if (e.Control) mods |= Native.MOD_CONTROL;
        if (e.Alt) mods |= Native.MOD_ALT;
        if (e.Shift) mods |= Native.MOD_SHIFT;
        if (mods == 0) return false;

        Keys k = e.KeyCode;
        if (k is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin) return false;
        if (!TryFormatKey(k, out string keyName)) return false;

        formatted = Format(mods, keyName);
        return true;
    }

    private static string Format(uint mods, string keyName)
    {
        var list = new List<string>(4);
        if ((mods & Native.MOD_CONTROL) != 0) list.Add("Ctrl");
        if ((mods & Native.MOD_ALT) != 0) list.Add("Alt");
        if ((mods & Native.MOD_SHIFT) != 0) list.Add("Shift");
        if ((mods & Native.MOD_WIN) != 0) list.Add("Win");
        list.Add(keyName);
        return string.Join("+", list);
    }

    private static bool TryFormatKey(Keys k, out string name)
    {
        if (k >= Keys.A && k <= Keys.Z) { name = k.ToString(); return true; }
        if (k >= Keys.D0 && k <= Keys.D9) { name = ((char)('0' + (k - Keys.D0))).ToString(); return true; }
        if (k >= Keys.F1 && k <= Keys.F12) { name = k.ToString(); return true; }
        name = k switch
        {
            Keys.Space => "Space",
            Keys.Insert => "Insert",
            Keys.Delete => "Delete",
            Keys.Home => "Home",
            Keys.End => "End",
            Keys.PageUp => "PageUp",
            Keys.PageDown => "PageDown",
            Keys.Pause => "Pause",
            _ => ""
        };
        return name.Length > 0;
    }

    private static bool TryParseKey(string token, out uint vk, out string name)
    {
        vk = 0;
        name = "";
        if (token.Length == 1)
        {
            char c = char.ToUpperInvariant(token[0]);
            if (c >= 'A' && c <= 'Z') { vk = c; name = c.ToString(); return true; }
            if (c >= '0' && c <= '9') { vk = c; name = c.ToString(); return true; }
        }
        if (token.Length >= 2 && (token[0] == 'F' || token[0] == 'f') && int.TryParse(token.Substring(1), out int fn) && fn >= 1 && fn <= 12)
        {
            vk = (uint)(Keys.F1 + (fn - 1));
            name = "F" + fn;
            return true;
        }
        Keys? special = token.ToUpperInvariant() switch
        {
            "SPACE" => Keys.Space,
            "INSERT" => Keys.Insert,
            "DELETE" => Keys.Delete,
            "HOME" => Keys.Home,
            "END" => Keys.End,
            "PAGEUP" => Keys.PageUp,
            "PAGEDOWN" => Keys.PageDown,
            "PAUSE" => Keys.Pause,
            _ => null
        };
        if (special.HasValue)
        {
            vk = (uint)special.Value;
            TryFormatKey(special.Value, out name);
            return true;
        }
        return false;
    }
}