using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using MediaColor = System.Windows.Media.Color;
using MediaColorConverter = System.Windows.Media.ColorConverter;

namespace OpenFinger.Control;

public enum OpenFingerResolvedTheme
{
    Light,
    Dark
}

public static class ThemeManager
{
    private const string PersonalizeKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string AppsUseLightThemeValue = "AppsUseLightTheme";
    private const int DwmwaUseImmersiveDarkMode = 20;

    // SetWindowPos 的 Z 序锚点：短暂切到置顶再切回，触发真实的激活链变化，
    // DWM 才会重新读取标题栏颜色属性（模拟消息 WM_NCACTIVATE 无效）
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private static readonly IntPtr HWND_NOTOPMOST = new(-2);
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOSIZE = 0x0001;

    private sealed record ThemePalette(
        string Bg,
        string Panel,
        string PanelAlt,
        string Border,
        string Text,
        string SubText,
        string Primary,
        string PrimaryHover,
        string PrimaryPressed,
        string Hover,
        string ControlPressed,
        string PrimarySoft,
        string ActiveBorder,
        string Input,
        string InputReadonly,
        string Track,
        string MutedPanel,
        string IconTile,
        string CodeBg,
        string CodeText,
        string WarningBg,
        string WarningBorder,
        string WarningText,
        string DangerBg,
        string DangerBorder,
        string DangerText,
        string InfoBg,
        string InfoBorder,
        string InfoText,
        string InfoAccent,
        string SuccessBg,
        string SuccessBorder,
        string SuccessText,
        string SuccessAccent,
        string NeutralAccent,
        string NeutralText,
        string SliderThumbHover,
        string SliderThumbPressed,
        string Shadow);

    private static readonly ThemePalette LightPalette = new(
        Bg: "#F5F7FA",
        Panel: "#FFFFFF",
        PanelAlt: "#F7F9FC",
        Border: "#DDE4EE",
        Text: "#0F172A",
        SubText: "#5F6B7C",
        Primary: "#2C63D6",
        PrimaryHover: "#255BC8",
        PrimaryPressed: "#214EAD",
        Hover: "#EEF3F8",
        ControlPressed: "#E8EDF5",
        PrimarySoft: "#F2F6FF",
        ActiveBorder: "#D7E3FB",
        Input: "#FFFFFF",
        InputReadonly: "#F8FAFC",
        Track: "#E2E8F0",
        MutedPanel: "#F1F5F9",
        IconTile: "#FFFFFF",
        CodeBg: "#0F172A",
        CodeText: "#E2E8F0",
        WarningBg: "#FFFBEB",
        WarningBorder: "#FDE68A",
        WarningText: "#B45309",
        DangerBg: "#FEF2F2",
        DangerBorder: "#FECACA",
        DangerText: "#B91C1C",
        InfoBg: "#EFF6FF",
        InfoBorder: "#DBEAFE",
        InfoText: "#1D4ED8",
        InfoAccent: "#3B82F6",
        SuccessBg: "#ECFDF5",
        SuccessBorder: "#A7F3D0",
        SuccessText: "#047857",
        SuccessAccent: "#10B981",
        NeutralAccent: "#94A3B8",
        NeutralText: "#64748B",
        SliderThumbHover: "#F2F6FF",
        SliderThumbPressed: "#E7EEFC",
        Shadow: "#0F172A");

    private static readonly ThemePalette DarkPalette = new(
        Bg: "#121212",
        Panel: "#1A1A1A",
        PanelAlt: "#202020",
        Border: "#343434",
        Text: "#F4F4F5",
        SubText: "#B7B7BC",
        Primary: "#7EA6FF",
        PrimaryHover: "#94B8FF",
        PrimaryPressed: "#6F95EA",
        Hover: "#242424",
        ControlPressed: "#2B2B2B",
        PrimarySoft: "#252525",
        ActiveBorder: "#4F74BA",
        Input: "#161616",
        InputReadonly: "#1E1E1E",
        Track: "#303030",
        MutedPanel: "#222222",
        IconTile: "#252525",
        CodeBg: "#161616",
        CodeText: "#EEEEEE",
        WarningBg: "#201B10",
        WarningBorder: "#5A461D",
        WarningText: "#F5C15C",
        DangerBg: "#241414",
        DangerBorder: "#5A2A2A",
        DangerText: "#FF9A9A",
        InfoBg: "#1B1D22",
        InfoBorder: "#3A4150",
        InfoText: "#A6C1FF",
        InfoAccent: "#7EA6FF",
        SuccessBg: "#132018",
        SuccessBorder: "#2F5A3E",
        SuccessText: "#7EE2A8",
        SuccessAccent: "#34D399",
        NeutralAccent: "#9CA3AF",
        NeutralText: "#C4C4C7",
        SliderThumbHover: "#2B2B2B",
        SliderThumbPressed: "#333333",
        Shadow: "#000000");

    /// <summary>主题过渡动画时长。设为 TimeSpan.Zero 可关闭动画（立即切换）。</summary>
    public static readonly TimeSpan ThemeTransitionDuration = TimeSpan.FromMilliseconds(500);

    /// <summary>是否已经应用过一次调色板。首次启动直接设色，不做动画。</summary>
    private static bool _paletteInitialized;

    /// <summary>记录已动画到目标的 brush，用于判断是否需要过渡。</summary>
    private static readonly Dictionary<string, MediaColor> CurrentBrushColors = new(StringComparer.Ordinal);

    /// <summary>本轮主题切换的目标色 / 起始色 / 起始时间 / 定时器。</summary>
    private static readonly Dictionary<string, MediaColor> _animTo = new(StringComparer.Ordinal);
    private static Dictionary<string, MediaColor> _animFrom = new(StringComparer.Ordinal);
    private static DateTime _animStartUtc;
    private static DispatcherTimer? _animTimer;

    /// <summary>资源字典里那些可动画的 brush 实例（未冻结）。动画只改它们的 Color，不替换资源。</summary>
    private static readonly Dictionary<string, SolidColorBrush> _animBrushes = new(StringComparer.Ordinal);

    public static OpenFingerResolvedTheme ApplyThemeMode(string? mode)
    {
        var resolved = Resolve(mode);
        CurrentResolvedTheme = resolved;
        ApplyPalette(resolved == OpenFingerResolvedTheme.Dark ? DarkPalette : LightPalette);
        return resolved;
    }

    public static OpenFingerResolvedTheme Resolve(string? mode)
    {
        var normalized = UiThemeCatalog.Normalize(mode);
        if (normalized == UiThemeCatalog.System)
        {
            return IsSystemUsingDarkApps() ? OpenFingerResolvedTheme.Dark : OpenFingerResolvedTheme.Light;
        }

        return normalized == UiThemeCatalog.Dark ? OpenFingerResolvedTheme.Dark : OpenFingerResolvedTheme.Light;
    }


    public static OpenFingerResolvedTheme CurrentResolvedTheme { get; private set; } = OpenFingerResolvedTheme.Light;

    public static bool IsDark => CurrentResolvedTheme == OpenFingerResolvedTheme.Dark;

    public static Brush GetBrush(string key, string fallback)
    {
        if (Application.Current?.TryFindResource(key) is Brush brush)
        {
            return brush;
        }

        var fallbackBrush = (SolidColorBrush)new BrushConverter().ConvertFromString(fallback)!;
        fallbackBrush.Freeze();
        return fallbackBrush;
    }

    public static string DescribeResolved(string? mode)
    {
        var normalized = UiThemeCatalog.Normalize(mode);
        if (normalized != UiThemeCatalog.System)
        {
            return UiThemeCatalog.GetLabel(normalized);
        }

        return Resolve(normalized) == OpenFingerResolvedTheme.Dark
            ? "跟随系统（当前深色）"
            : "跟随系统（当前浅色）";
    }

    public static void ApplyWindowChrome(Window window, string? mode)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            var useDark = Resolve(mode) == OpenFingerResolvedTheme.Dark ? 1 : 0;
            var dwmResult = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref useDark, sizeof(int));

            // DWM 缓存了标题栏颜色，只在真实激活状态变化时才重读。
            // 模拟消息（WM_NCACTIVATE / SWP_FRAMECHANGED）都无效；短暂切到置顶再切回
            // 会触发真实的 Z 序/激活链变化，标题栏随即按新属性重绘，且无可见闪烁。
            var up = SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE);
            var down = SetWindowPos(hwnd, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE);

            MainWindow.DebugLog("theme", $"ApplyWindowChrome: hwnd={hwnd}, useDark={useDark}, dwmResult={dwmResult}, up={up}, down={down}, mode={mode}");
        }
        catch
        {
            // Cosmetic only. Ignore older Windows / unsupported desktop composition states.
        }
    }

    private static void ApplyPalette(ThemePalette palette)
    {
        SetColor("ColorBg", palette.Bg);
        SetColor("ColorPanel", palette.Panel);
        SetColor("ColorPanelAlt", palette.PanelAlt);
        SetColor("ColorBorder", palette.Border);
        SetColor("ColorText", palette.Text);
        SetColor("ColorSubText", palette.SubText);
        SetColor("ColorPrimary", palette.Primary);
        SetColor("ColorPrimaryHover", palette.PrimaryHover);
        SetColor("ColorPrimaryPressed", palette.PrimaryPressed);
        SetColor("ColorHover", palette.Hover);
        SetColor("ColorControlPressed", palette.ControlPressed);
        SetColor("ColorPrimarySoft", palette.PrimarySoft);
        SetColor("ColorActiveBorder", palette.ActiveBorder);
        SetColor("ColorInput", palette.Input);
        SetColor("ColorInputReadonly", palette.InputReadonly);
        SetColor("ColorTrack", palette.Track);
        SetColor("ColorMutedPanel", palette.MutedPanel);
        SetColor("ColorIconTile", palette.IconTile);
        SetColor("ColorCodeBg", palette.CodeBg);
        SetColor("ColorCodeText", palette.CodeText);
        SetColor("ColorWarningBg", palette.WarningBg);
        SetColor("ColorWarningBorder", palette.WarningBorder);
        SetColor("ColorWarningText", palette.WarningText);
        SetColor("ColorDangerBg", palette.DangerBg);
        SetColor("ColorDangerBorder", palette.DangerBorder);
        SetColor("ColorDangerText", palette.DangerText);
        SetColor("ColorInfoBg", palette.InfoBg);
        SetColor("ColorInfoBorder", palette.InfoBorder);
        SetColor("ColorInfoText", palette.InfoText);
        SetColor("ColorInfoAccent", palette.InfoAccent);
        SetColor("ColorSuccessBg", palette.SuccessBg);
        SetColor("ColorSuccessBorder", palette.SuccessBorder);
        SetColor("ColorSuccessText", palette.SuccessText);
        SetColor("ColorSuccessAccent", palette.SuccessAccent);
        SetColor("ColorNeutralAccent", palette.NeutralAccent);
        SetColor("ColorNeutralText", palette.NeutralText);
        SetColor("ColorSliderThumbHover", palette.SliderThumbHover);
        SetColor("ColorSliderThumbPressed", palette.SliderThumbPressed);
        SetColor("ColorShadow", palette.Shadow);

        SetBrush("BrushBg", palette.Bg);
        SetBrush("BrushPanel", palette.Panel);
        SetBrush("BrushPanelAlt", palette.PanelAlt);
        SetBrush("BrushBorder", palette.Border);
        SetBrush("BrushText", palette.Text);
        SetBrush("BrushSubText", palette.SubText);
        SetBrush("BrushPrimary", palette.Primary);
        SetBrush("BrushPrimaryHover", palette.PrimaryHover);
        SetBrush("BrushPrimaryPressed", palette.PrimaryPressed);
        SetBrush("BrushHover", palette.Hover);
        SetBrush("BrushControlPressed", palette.ControlPressed);
        SetBrush("BrushPrimarySoft", palette.PrimarySoft);
        SetBrush("BrushActiveBorder", palette.ActiveBorder);
        SetBrush("BrushInput", palette.Input);
        SetBrush("BrushInputReadonly", palette.InputReadonly);
        SetBrush("BrushTrack", palette.Track);
        SetBrush("BrushMutedPanel", palette.MutedPanel);
        SetBrush("BrushIconTile", palette.IconTile);
        SetBrush("BrushCodeBg", palette.CodeBg);
        SetBrush("BrushCodeText", palette.CodeText);
        SetBrush("BrushWarningBg", palette.WarningBg);
        SetBrush("BrushWarningBorder", palette.WarningBorder);
        SetBrush("BrushWarningText", palette.WarningText);
        SetBrush("BrushDangerBg", palette.DangerBg);
        SetBrush("BrushDangerBorder", palette.DangerBorder);
        SetBrush("BrushDangerText", palette.DangerText);
        SetBrush("BrushInfoBg", palette.InfoBg);
        SetBrush("BrushInfoBorder", palette.InfoBorder);
        SetBrush("BrushInfoText", palette.InfoText);
        SetBrush("BrushInfoAccent", palette.InfoAccent);
        SetBrush("BrushSuccessBg", palette.SuccessBg);
        SetBrush("BrushSuccessBorder", palette.SuccessBorder);
        SetBrush("BrushSuccessText", palette.SuccessText);
        SetBrush("BrushSuccessAccent", palette.SuccessAccent);
        SetBrush("BrushNeutralAccent", palette.NeutralAccent);
        SetBrush("BrushNeutralText", palette.NeutralText);
        SetBrush("BrushSliderThumbHover", palette.SliderThumbHover);
        SetBrush("BrushSliderThumbPressed", palette.SliderThumbPressed);

        // 启动渐变（首次直接设色，后续逐帧插值）
        BeginBrushTransition();
    }

    private static bool IsSystemUsingDarkApps()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKeyPath);
            var raw = key?.GetValue(AppsUseLightThemeValue);
            return raw is int intValue ? intValue == 0 : raw is long longValue && longValue == 0;
        }
        catch
        {
            return false;
        }
    }

    private static void SetColor(string key, string value)
    {
        if (Application.Current?.Resources is null)
        {
            return;
        }

        var color = (MediaColor)MediaColorConverter.ConvertFromString(value)!;
        Application.Current.Resources[key] = color;
    }

    /// <summary>
    /// 只记录 brush 的目标色，不立刻替换资源。真正的渐变由 BeginBrushTransition 逐帧插值完成。
    /// 直接替换资源是已验证能驱动 DynamicResource 的方式，所以逐帧替换插值色一定能看到过渡。
    /// </summary>
    private static void SetBrush(string key, string value)
    {
        var target = (MediaColor)MediaColorConverter.ConvertFromString(value)!;
        _animTo[key] = target;
    }

    /// <summary>启动/重启主题色过渡：从当前色线性插到目标色，每帧替换资源。</summary>
    private static void BeginBrushTransition()
    {
        if (Application.Current?.Resources is null)
        {
            return;
        }

        // 首次：为每个 brush 建一个【未冻结】的常驻实例放进资源字典。
        // 之后动画只改这些实例的 Color，不替换资源 → DynamicResource 绑定无需重建，顺滑无卡顿。
        if (!_paletteInitialized)
        {
            _animBrushes.Clear();
            foreach (var kv in _animTo)
            {
                var brush = new SolidColorBrush(kv.Value);   // 未冻结，可动画
                Application.Current.Resources[kv.Key] = brush;
                _animBrushes[kv.Key] = brush;
                CurrentBrushColors[kv.Key] = kv.Value;
            }

            _paletteInitialized = true;
            return;
        }

        // 起点 = 每个 brush 的当前色（若正在动画，就是当时的中间色 → 平滑接续）
        _animFrom = new Dictionary<string, MediaColor>(CurrentBrushColors, StringComparer.Ordinal);
        foreach (var kv in _animTo)
        {
            if (!_animFrom.ContainsKey(kv.Key))
            {
                _animFrom[kv.Key] = kv.Value;
            }
        }

        _animStartUtc = DateTime.UtcNow;

        if (_animTimer is null)
        {
            _animTimer = new DispatcherTimer(DispatcherPriority.Render)
            {
                Interval = TimeSpan.FromMilliseconds(16)
            };
            _animTimer.Tick += OnAnimTick;
        }

        _animTimer.Start();
    }

    private static void OnAnimTick(object? sender, EventArgs e)
    {
        if (Application.Current?.Resources is null)
        {
            return;
        }

        var elapsed = DateTime.UtcNow - _animStartUtc;
        var linear = Math.Clamp(elapsed.TotalMilliseconds / ThemeTransitionDuration.TotalMilliseconds, 0.0, 1.0);

        // 缓入缓出（Cubic EaseInOut）：起止柔和、中段略快，比匀速更顺滑
        var t = EaseInOutCubic(linear);

        foreach (var kv in _animTo)
        {
            var from = _animFrom.TryGetValue(kv.Key, out var c) ? c : kv.Value;
            var interpolated = LerpColor(from, kv.Value, t);
            CurrentBrushColors[kv.Key] = interpolated;

            // 只改常驻 brush 实例的 Color（不替换资源、不新建对象）→ 绑定不重建，顺滑
            if (_animBrushes.TryGetValue(kv.Key, out var brush) && !brush.IsFrozen)
            {
                brush.Color = interpolated;
            }
            else
            {
                // 兜底：实例丢失/被冻结时才替换资源
                Application.Current.Resources[kv.Key] = new SolidColorBrush(interpolated);
            }
        }

        if (t >= 1)
        {
            _animTimer?.Stop();
        }
    }

    /// <summary>Cubic 缓入缓出：首尾速度为零，中段平滑加速再减速。</summary>
    private static double EaseInOutCubic(double t)
    {
        return t < 0.5
            ? 4.0 * t * t * t
            : 1.0 - Math.Pow(-2.0 * t + 2.0, 3.0) / 2.0;
    }

    /// <summary>颜色线性插值。</summary>
    private static MediaColor LerpColor(MediaColor a, MediaColor b, double t)
    {
        return MediaColor.FromArgb(
            (byte)Math.Round(a.A + (b.A - a.A) * t),
            (byte)Math.Round(a.R + (b.R - a.R) * t),
            (byte)Math.Round(a.G + (b.G - a.G) * t),
            (byte)Math.Round(a.B + (b.B - a.B) * t));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int attributeValue, int attributeSize);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint flags);
}
