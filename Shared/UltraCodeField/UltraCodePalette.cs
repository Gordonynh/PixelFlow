using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace ClassIsland.UltraCodeShared;

/// <summary>
/// UltraCode 像素场的调色板。
/// </summary>
/// <remarks>
/// 这里不自己实现取色，直接接到应用已有的主题色管线上：<br/>
/// <c>Settings.ColorSource</c>（自定义 / 壁纸取色 / 屏幕取色 / 系统色）
/// → <c>MainWindow.UpdateTheme</c> → <c>IThemeService.SetTheme</c>
/// → FluentAvalonia 生成的 <c>SystemAccentColor</c> 资源。<br/>
/// 本类只做一件事：把内置的那套紫色参考色阶整体搬到主题色的色相上。
/// <para/>
/// <b>纯色模式（默认）。</b>老算法保留参考色阶的亮度、并把饱和度乘上主题色自身的饱和度，
/// 结果是两道天花板叠在一起：系统强调色的 S 通常只有 0.6 左右，等于先打六折；
/// 而 HSL 里彩度 <c>C = (1 - |2L - 1|) × S</c>，参考色阶最亮端 L 约 0.92，
/// <b>不管 S 怎么调，落到 RGB 上彩度都不超过 0.16</b>。所以饱和度滑块拉到头也还是发灰。<br/>
/// 现在改成：饱和度直接取该色相能承载的最大值，亮度压进 0.5 附近的窄带
/// （L = 0.5 正是彩度最大的地方，也就是「最鲜艳的纯色」），
/// 色阶「浅→深」的爬升形状保留，但整条都待在高彩度区。
/// 饱和度滑块变成「往纯色靠多少」的权重，调到 0 就退回老观感。
/// </remarks>
public static class UltraCodePalette
{
    // FluentAvalonia 会把主题色写进这几个键。优先取基准色，取不到再退到亮/暗变体，
    // 都取不到（比如设计器里没有加载 FluentAvaloniaTheme）就用参考色阶自己的色相。
    private static readonly string[] AccentResourceKeys =
        ["SystemAccentColor", "SystemAccentColorLight1", "SystemAccentColorDark1"];

    #region 参考色阶（原 Claude UltraCode 紫色版本）

    private static readonly Color[] ReferenceGradient =
    [
        Color.FromRgb(0xEE, 0xEB, 0xE9),
        Color.FromRgb(0xEC, 0xE9, 0xE7),
        Color.FromRgb(0xE2, 0xDC, 0xE3),
        Color.FromRgb(0xD5, 0xCA, 0xDC),
        Color.FromRgb(0xC8, 0xB5, 0xD4),
        Color.FromRgb(0xBD, 0xA6, 0xCC),
        Color.FromRgb(0xB5, 0x9B, 0xC6)
    ];

    private static readonly double[] GradientOffsets = [0.00, 0.18, 0.32, 0.48, 0.68, 0.82, 1.00];

    private static readonly Color ReferenceLeft = Color.FromRgb(210, 206, 214);
    private static readonly Color ReferenceHighlight = Color.FromRgb(216, 204, 228);
    private static readonly Color ReferencePeak = Color.FromRgb(232, 224, 242);

    private static readonly Color[] ReferenceTones =
    [
        Color.FromRgb(156, 120, 192), Color.FromRgb(156, 120, 192), // deepViolet
        Color.FromRgb(156, 132, 192), Color.FromRgb(156, 132, 192), // deepMid
        Color.FromRgb(168, 144, 204), Color.FromRgb(168, 144, 204), Color.FromRgb(168, 144, 204), // midPurple
        Color.FromRgb(168, 156, 204), Color.FromRgb(168, 156, 204), // softMid
        Color.FromRgb(180, 168, 204), // softLilac
        Color.FromRgb(192, 180, 204) // paleCool
    ];

    /// <summary>参考色阶自身的主色，用作取不到主题色时的兜底。</summary>
    private static readonly Color FallbackAccent = Color.FromRgb(0x9C, 0x78, 0xC0);

    /// <summary>纯色模式的亮度带中心。HSL 里 L=0.5 是彩度最大的位置。</summary>
    private const double VividCenter = 0.50;

    /// <summary>纯色模式的亮度带基准宽度，再乘以对比度设置。</summary>
    private const double VividSpan = 0.20;

    /// <summary>参考色阶的亮度范围，用来把原亮度线性映射进纯色亮度带。</summary>
    private static readonly double RefLightnessMin;

    private static readonly double RefLightnessMax;

    static UltraCodePalette()
    {
        var min = double.MaxValue;
        var max = double.MinValue;
        foreach (var color in AllReferenceColors())
        {
            var l = color.ToHsl().L;
            min = Math.Min(min, l);
            max = Math.Max(max, l);
        }

        RefLightnessMin = min;
        RefLightnessMax = max;
    }

    private static Color[] AllReferenceColors()
    {
        var all = new Color[ReferenceGradient.Length + ReferenceTones.Length + 3];
        ReferenceGradient.CopyTo(all, 0);
        ReferenceTones.CopyTo(all, ReferenceGradient.Length);
        all[^3] = ReferenceLeft;
        all[^2] = ReferenceHighlight;
        all[^1] = ReferencePeak;
        return all;
    }

    #endregion

    // 这些实例一经创建就不再替换，只改内容——XAML 里用 {x:Static} 拿到的是实例引用，
    // 换实例的话已经加载好的模板是不会跟着变的，改内容才能让主题色实时生效。
    private static readonly LinearGradientBrush BaseGradientBrush = new()
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative)
    };

    // 文字三支画笔由 UltraCodeBrushes 自己持有，这里直接把算好的颜色写进实例。
    // 旧实现是按键名去 Application 里找画笔实例，但 ClassIsland 的主题是挂在
    // 主窗口内部的 ResourceLoaderBorder 上的，Application 查不到 → 颜色从来没写进去过。
    // 详见 UltraCodeBrushes 的注释。

    private static Color _appliedAccent;
    private static (double Saturation, double Contrast, double Brightness, UltraCodeTextColorMode Mode, uint Color) _appliedTuning;
    private static bool _initialized;
    private static bool _foregroundApplied;

    /// <summary>像素场底下的连续渐变。主界面其余部分需要与遮罩衔接时可直接复用。</summary>
    public static IBrush BaseGradient
    {
        get
        {
            EnsureInitialized();
            return BaseGradientBrush;
        }
    }

    /// <summary>像素场最左侧的雾色。</summary>
    public static double[] LeftColor { get; private set; } = ToChannels(ReferenceLeft);

    /// <summary>像素点亮起时混入的高光色。</summary>
    public static double[] HighlightColor { get; private set; } = ToChannels(ReferenceHighlight);

    /// <summary>最亮那一档像素的颜色。</summary>
    public static double[] PeakColor { get; private set; } = ToChannels(ReferencePeak);

    /// <summary>像素场的色调环，绘制时按位置与时间在环上漂移取样。</summary>
    public static double[][] Tones { get; private set; } = Array.ConvertAll(ReferenceTones, ToChannels);

    /// <summary>色调环各通道的下界，用来约束绘制时叠加的色度抖动。</summary>
    public static double[] ToneFloor { get; private set; } = [0, 0, 0];

    /// <summary>色调环各通道的上界。</summary>
    public static double[] ToneCeiling { get; private set; } = [255, 255, 255];

    /// <summary>
    /// 压在像素场上的文字色。
    /// </summary>
    /// <remarks>
    /// 纯色模式下背景可能是任意亮度的高饱和色（纯黄很亮、纯蓝很暗），
    /// 固定的深色文字压不住。默认按背景实际的相对亮度在「近黑」「近白」之间选；
    /// 用户在设置页里勾了「自定义文字颜色」时就直接用他选的那支。
    /// 别的窗口要在像素场上写字，应当直接用这个值而不是自己写死。
    /// </remarks>
    public static Color ForegroundColor { get; private set; } = Color.FromRgb(0x2E, 0x1F, 0x40);

    /// <summary>
    /// 自适应模式下，压在强调色（色带）上的那段文字用的颜色。
    /// </summary>
    /// <remarks>
    /// 按强调色自己的亮度择优：色带够亮就配近黑，色带够暗就配近白。
    /// 纯色模式下这个值仍然会算出来，只是没人用。
    /// </remarks>
    public static Color OnAccentColor { get; private set; } = Color.FromRgb(0x2E, 0x1F, 0x40);

    /// <summary>
    /// 自适应模式下，压在提醒条底色上的那段文字用的颜色。
    /// </summary>
    /// <remarks>
    /// 底色跟着应用主题走：暗色主题配近白，亮色主题配近黑。
    /// </remarks>
    public static Color OnBackgroundColor { get; private set; } = Color.FromRgb(0xFF, 0xFF, 0xFF);

    /// <summary>自适应模式下，强调色侧文字与色带的对比度。设置页里显示用。</summary>
    public static double OnAccentContrastRatio { get; private set; } = 1.0;

    /// <summary>自适应模式下，底色侧文字与底色的对比度。设置页里显示用。</summary>
    public static double OnBackgroundContrastRatio { get; private set; } = 1.0;

    /// <summary>文字色与背景平均亮度的实测对比度。设置页里用来自证可读性。</summary>
    public static double ForegroundContrastRatio { get; private set; } = 1.0;

    /// <summary>
    /// 文字色与像素场里最不利的那一档颜色的对比度。
    /// </summary>
    /// <remarks>
    /// 采样的是底色渐变、色调环与高光色，不含最亮的那一小撮峰值像素——
    /// 那些只有几个像素宽，拿它算出来的数字没有参考价值。
    /// </remarks>
    public static double ForegroundWorstContrastRatio { get; private set; } = 1.0;

    /// <summary>
    /// 提醒文字的描边色。
    /// </summary>
    /// <remarks>
    /// 单靠文字颜色没法保证可读性：像素场里同时存在接近白的高光和压得很暗的格子，
    /// 任何一支固定颜色都会在某一侧丢掉对比。描边是在字的边缘制造对比，
    /// 所以它取文字色的反相那一侧：亮字配暗描边、暗字配亮描边。
    /// </remarks>
    public static Color ShadowColor { get; private set; } = Color.FromRgb(0x10, 0x10, 0x14);

    /// <summary>当前生效的主题色。</summary>
    public static Color Accent => _initialized ? _appliedAccent : ResolveAccent();

    /// <summary>
    /// 文字色 / 描边色刷新完成。
    /// </summary>
    /// <remarks>
    /// 设置页的实时预览与 XAML 上的描边效果都挂在这个事件上——
    /// 主题色一变（换壁纸、切主题色）它们要跟着重新取色。
    /// </remarks>
    public static event EventHandler? ForegroundApplied;

    /// <summary>
    /// 重新读取主题色并刷新整套调色板。主题色没变时是空操作，可以每次播动画时无脑调用。
    /// </summary>
    public static void Refresh()
    {
        var accent = ResolveAccent();
        var tuning = TuningSignature();

        // _foregroundApplied 这个条件是给启动早期兜底的：调色板可能在主题样式挂上来之前就被取值，
        // 那时候找不到画笔实例，之后必须还有机会补上，不能被「没变化」这条给挡掉。
        if (_initialized && _foregroundApplied && accent == _appliedAccent && tuning == _appliedTuning)
        {
            return;
        }

        _appliedAccent = accent;
        _appliedTuning = tuning;
        _initialized = true;
        Apply(accent.ToHsl());
    }

    /// <summary>把影响配色的用户参数打包成一个值，用来判断要不要重算。</summary>
    private static (double Saturation, double Contrast, double Brightness, UltraCodeTextColorMode Mode, uint Color) TuningSignature()
    {
        var t = UltraCodeTuning.Current;
        var custom = t.CustomTextColor;
        var packed = ((uint)custom.A << 24) | ((uint)custom.R << 16) | ((uint)custom.G << 8) | custom.B;
        // 取色方式必须一起打包：纯色和自适应都不带自定义色，
        // 不加这一项的话切换模式时调色板会以为「什么都没变」而不重算。
        return (t.Saturation, t.Contrast, t.Brightness, t.TextColorMode, packed);
    }

    /// <summary>强制重算，忽略「没变化」的短路判断。设置页拖滑块时走这条。</summary>
    public static void Invalidate()
    {
        _initialized = false;
        Refresh();
    }

    private static void EnsureInitialized()
    {
        if (!_initialized)
        {
            Refresh();
        }
    }

    private static void Apply(HslColor accent)
    {
        var gradient = new Color[ReferenceGradient.Length];
        for (var i = 0; i < ReferenceGradient.Length; i++)
        {
            gradient[i] = Retint(ReferenceGradient[i], accent);
        }

        BaseGradientBrush.GradientStops.Clear();
        for (var i = 0; i < gradient.Length; i++)
        {
            BaseGradientBrush.GradientStops.Add(new GradientStop(gradient[i], GradientOffsets[i]));
        }

        LeftColor = ToChannels(Retint(ReferenceLeft, accent));
        Tones = Array.ConvertAll(ReferenceTones, tone => ToChannels(Retint(tone, accent)));
        HighlightColor = ToChannels(Retint(ReferenceHighlight, accent));
        PeakColor = ToChannels(Retint(ReferencePeak, accent));

        // 绘制时会往色调上叠一层随机色度抖动，这里给出允许游走的范围：
        // 比色调环本身略宽一点，够抖出层次，又不至于跑出这套配色的性格。
        var floor = new double[3];
        var ceiling = new double[3];
        for (var channel = 0; channel < 3; channel++)
        {
            var min = double.MaxValue;
            var max = double.MinValue;
            foreach (var tone in Tones)
            {
                min = Math.Min(min, tone[channel]);
                max = Math.Max(max, tone[channel]);
            }

            floor[channel] = Math.Max(0, min - 14);
            ceiling[channel] = Math.Min(255, max + 8);
        }

        ToneFloor = floor;
        ToneCeiling = ceiling;

        ApplyForeground(accent, gradient);
    }

    /// <summary>
    /// 决定文字色 / 描边色，并写进 <see cref="UltraCodeBrushes"/> 里那三支画笔。
    /// </summary>
    private static void ApplyForeground(HslColor accent, Color[] background)
    {
        var backgroundLuminance = 0.0;
        foreach (var color in background)
        {
            backgroundLuminance += RelativeLuminance(color);
        }

        backgroundLuminance /= Math.Max(1, background.Length);

        var tuning = UltraCodeTuning.Current;
        Color winner;
        double ratio;

        // 两个候选都带一点主题色相，免得文字看起来像是另一套配色里掉出来的。
        // 深色候选留高饱和（暗处彩度本来就低，留着才有色彩感）；
        // 浅色候选压低饱和，否则浅色高饱和会和背景糊在一起。
        var dark = new HslColor(1, accent.H, 0.55, 0.12).ToRgb();
        var light = new HslColor(1, accent.H, 0.16, 0.97).ToRgb();

        var darkRatio = ContrastRatio(backgroundLuminance, RelativeLuminance(dark));
        var lightRatio = ContrastRatio(backgroundLuminance, RelativeLuminance(light));

        // 带内（色带上）用哪支：跟色带自己的亮度比。
        OnAccentColor = darkRatio >= lightRatio ? dark : light;
        OnAccentContrastRatio = Math.Max(darkRatio, lightRatio);

        // 带外（提醒条底色上）用哪支：暗色主题近白，亮色主题近黑。
        OnBackgroundColor = IsLightTheme() ? dark : light;
        OnBackgroundContrastRatio = ContrastRatio(
            IsLightTheme() ? RelativeLuminance(dark) : RelativeLuminance(light),
            IsLightTheme() ? RelativeLuminance(light) : RelativeLuminance(dark));

        switch (tuning.TextColorMode)
        {
            case UltraCodeTextColorMode.Custom:
                // 用户自己挑的颜色，直接生效。对比度只作为设置页里的读数，
                // 不拿它去否决用户的选择——他可能就是想要某种风格。
                winner = tuning.CustomTextColor;
                ratio = ContrastRatio(backgroundLuminance, RelativeLuminance(winner));
                break;

            case UltraCodeTextColorMode.Auto:
                // 自适应：整条文字默认用底色侧的颜色，
                // 具体哪一段用近黑、哪一段用近白，由自适应引擎按位置逐段决定。
                winner = OnBackgroundColor;
                ratio = ContrastRatio(backgroundLuminance, RelativeLuminance(winner));
                break;

            default:
                // 纯色：自动择优出一支单色，整条文字统一用它。
                winner = darkRatio >= lightRatio ? dark : light;
                ratio = Math.Max(darkRatio, lightRatio);
                break;
        }

        ForegroundColor = winner;
        ForegroundContrastRatio = ratio;
        ForegroundWorstContrastRatio = WorstContrastRatio(winner, background);
        ShadowColor = PickShadowColor(winner, backgroundLuminance, accent);

        // 直接把颜色写进插件自己持有的画笔实例，再把实例发布到 Application.Resources，
        // 供主题里的 StaticResource 别名解析。这一句不再依赖“按资源键查找”，
        // 所以无论主题挂在应用级还是主窗口级都能生效。
        var applied = UltraCodeBrushes.Apply(winner);

        _foregroundApplied = applied;
        ForegroundApplied?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>
    /// 文字色和最不利的那一档背景的对比度。采样底色渐变、色调环、雾色与高光色。
    /// </summary>
    private static double WorstContrastRatio(Color foreground, Color[] background)
    {
        var foregroundLuminance = RelativeLuminance(foreground);
        var worst = double.MaxValue;

        foreach (var color in background)
        {
            worst = Math.Min(worst, ContrastRatio(foregroundLuminance, RelativeLuminance(color)));
        }

        foreach (var tone in Tones)
        {
            worst = Math.Min(worst, ContrastRatio(foregroundLuminance, RelativeLuminance(FromChannels(tone))));
        }

        worst = Math.Min(worst, ContrastRatio(foregroundLuminance, RelativeLuminance(FromChannels(LeftColor))));
        worst = Math.Min(worst, ContrastRatio(foregroundLuminance, RelativeLuminance(FromChannels(HighlightColor))));

        return worst == double.MaxValue ? 1.0 : worst;
    }

    /// <summary>
    /// 按文字色选描边色：文字比背景亮就给暗描边，反之给亮描边。
    /// </summary>
    /// <remarks>
    /// 描边的作用是在字的边缘和背景之间硬造一条对比，所以它必须站在文字的反面。
    /// 两支都只带一点主题色相，免得描边看起来像另一套配色。
    /// </remarks>
    private static Color PickShadowColor(Color foreground, double backgroundLuminance, HslColor accent)
    {
        var textIsLight = RelativeLuminance(foreground) >= backgroundLuminance;
        return textIsLight
            ? new HslColor(1, accent.H, 0.30, 0.06).ToRgb()
            : new HslColor(1, accent.H, 0.10, 0.985).ToRgb();
    }

    /// <summary>
    /// 把参考色搬到主题色的色相上。
    /// </summary>
    /// <remarks>
    /// 色相直接替换；饱和度与亮度在「老观感」和「纯色」之间按
    /// <see cref="IUltraCodeTuning.Saturation"/> 插值，到 2.0 就是完全的纯色。
    /// </remarks>
    private static Color Retint(Color source, HslColor accent)
    {
        var t = UltraCodeTuning.Current;
        var hsl = source.ToHsl();

        // 往纯色靠多少。滑块到 2.0 及以上 = 完全纯色。
        var pure = Math.Clamp(t.Saturation / 2.0, 0.0, 1.0);
        var contrast = Math.Max(0.1, t.Contrast);

        // 老算法：饱和度随主题色自身的饱和度缩放，亮度按对比度绕中灰拉开。
        var referenceSaturation =
            Math.Clamp(hsl.S * (0.30 + accent.S * 1.05) * Math.Min(t.Saturation, 1.0), 0.0, 1.0);
        var referenceLightness = 0.5 + (hsl.L - 0.5) * contrast + t.Brightness;

        // 纯色算法：饱和度拉满；亮度线性映射进 0.5 附近的窄带，保住彩度。
        var extent = RefLightnessMax - RefLightnessMin;
        var normalized = extent < 1e-6 ? 0.5 : (hsl.L - RefLightnessMin) / extent;
        var span = Math.Clamp(VividSpan * contrast, 0.04, 0.46);
        var vividLightness = VividCenter + t.Brightness + (normalized - 0.5) * span;

        var saturation = Math.Clamp(Mix(referenceSaturation, 1.0, pure), 0.0, 1.0);
        var lightness = Math.Clamp(Mix(referenceLightness, vividLightness, pure), 0.0, 1.0);

        return new HslColor(hsl.A, accent.H, saturation, lightness).ToRgb();
    }

    /// <summary>应用是不是浅色主题。决定提醒条底色上该配近黑还是近白。</summary>
    private static bool IsLightTheme() =>
        Application.Current?.RequestedThemeVariant == ThemeVariant.Light;

    private static Color ResolveAccent()
    {
        if (Application.Current is not { } app)
        {
            return FallbackAccent;
        }

        foreach (var key in AccentResourceKeys)
        {
            if (!app.TryFindResource(key, app.ActualThemeVariant, out var value))
            {
                continue;
            }

            switch (value)
            {
                case Color color:
                    return color;
                case SolidColorBrush brush:
                    return brush.Color;
            }
        }

        return FallbackAccent;
    }

    #region 对比度

    /// <summary>WCAG 相对亮度。</summary>
    private static double RelativeLuminance(Color color) =>
        0.2126 * ToLinear(color.R) + 0.7152 * ToLinear(color.G) + 0.0722 * ToLinear(color.B);

    private static double ToLinear(byte channel)
    {
        var v = channel / 255.0;
        return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
    }

    private static double ContrastRatio(double a, double b)
    {
        var hi = Math.Max(a, b);
        var lo = Math.Min(a, b);
        return (hi + 0.05) / (lo + 0.05);
    }

    #endregion

    private static double Mix(double from, double to, double amount) => from + (to - from) * amount;

    private static double[] ToChannels(Color color) => [color.R, color.G, color.B];

    private static Color FromChannels(double[] channels) => Color.FromRgb(
        (byte)Math.Clamp(Math.Round(channels[0]), 0, 255),
        (byte)Math.Clamp(Math.Round(channels[1]), 0, 255),
        (byte)Math.Clamp(Math.Round(channels[2]), 0, 255));
}
