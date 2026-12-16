using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia.Media;
using ClassIsland.Core.Converters;
using ClassIsland.UltraCodeShared;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ClassIsland.UltraCode;

/// <summary>
/// UltraCode 动画的可调参数。全局单例，设置页直接绑这上面。
/// </summary>
/// <remarks>
/// 实现了 <see cref="ObservableObject"/>，所以主题 XAML 里可以用
/// <c>{Binding Source={x:Static uc:UltraCodeOptions.Current}, Path=...}</c> 直接绑，
/// 改完立刻生效，不用重启也不用重载主题。
/// </remarks>
public partial class UltraCodeOptions : ObservableObject, IUltraCodeTuning
{
    /// <summary>全局实例。</summary>
    public static UltraCodeOptions Current { get; private set; } = new();

    private static string? _configPath;

    #region 动画强度

    /// <summary>
    /// 动画层整体不透明度。
    /// </summary>
    /// <remarks>
    /// 刻意**不跟随**主界面的「背景不透明度」。原来跟随的时候，
    /// 用户把主界面调透一点，提醒动画就跟着一起淡到几乎看不见了——
    /// 但提醒本来就是要被看清的，这两件事不该绑在一起。
    /// </remarks>
    [ObservableProperty] private double _animationOpacity = 0.92;

    /// <summary>闪烁像素层的亮度倍率。底色渐变不受影响。</summary>
    [ObservableProperty] private double _pixelIntensity = 1.95;

    #endregion

    #region 取色微调（在系统自动取色的基础上）

    /// <summary>
    /// 往「主题色的纯色」靠多少。0 = 保留参考色阶原本的灰调，2.0 及以上 = 完全的纯色。
    /// </summary>
    /// <remarks>
    /// 默认 3.0，也就是直接用主题色最鲜艳的那一档。
    /// 老算法把饱和度乘上主题色自身的饱和度、又保留了参考色阶接近纯白的亮度，
    /// 两道天花板叠在一起，滑块拉到头也还是发灰；现在这个值是纯色插值的权重。
    /// </remarks>
    [ObservableProperty] private double _saturation = 3.0;

    /// <summary>对比度。以中灰为轴拉开明暗，1.0 为不变。</summary>
    [ObservableProperty] private double _contrast = 1.45;

    /// <summary>亮度偏移。正数整体提亮，负数压暗。</summary>
    [ObservableProperty] private double _brightness = 0.07;

    #endregion

    #region 提醒文字

    /// <summary>
    /// 旧字段（1.2.x 的「使用自定义文字颜色」开关）。
    /// </summary>
    /// <remarks>
    /// 保留只为读取老配置。现在取色方式由 <see cref="TextColorMode"/> 决定，
    /// 这个字段会跟着它同步，免得下次启动又迁移一遍。
    /// </remarks>
    public bool UseCustomTextColor { get; set; }

    private UltraCodeTextColorMode? _textColorModeRaw;

    /// <summary>
    /// 提醒文字的取色方式（存盘字段）。
    /// </summary>
    /// <remarks>
    /// 可空是为了认出「老配置里根本没有这个字段」，那种情况按旧的开关迁移。
    /// </remarks>
    [JsonPropertyName("TextColorMode")]
    public UltraCodeTextColorMode? TextColorModeRaw
    {
        get => _textColorModeRaw;
        set
        {
            if (_textColorModeRaw == value)
            {
                return;
            }

            _textColorModeRaw = value;

            // 旧字段跟着走，两个字段永远保持一致。
            UseCustomTextColor = value == UltraCodeTextColorMode.Custom;

            OnPropertyChanged(nameof(TextColorModeRaw));
            OnPropertyChanged(nameof(TextColorMode));
            OnPropertyChanged(nameof(TextColorModeIndex));
            OnPropertyChanged(nameof(IsCustomTextColor));
            OnPropertyChanged(nameof(TextHaloAvailable));
            OnPropertyChanged(nameof(CanAdjustTextHalo));
            OnPropertyChanged(nameof(TextEffect));
            InvalidatePalette();
        }
    }

    /// <summary>
    /// 生效的取色方式。
    /// </summary>
    /// <remarks>
    /// 没写过这个字段时（新装、或老配置还没迁移）默认自适应。
    /// </remarks>
    [JsonIgnore]
    public UltraCodeTextColorMode TextColorMode => _textColorModeRaw ?? UltraCodeTextColorMode.Auto;

    /// <summary>
    /// 取色方式下拉框用的索引。索引和 <see cref="UltraCodeTextColorMode"/> 一一对应。
    /// </summary>
    /// <remarks>
    /// 设置页的下拉框直接绑这个属性（和同一页上其它滑块一样的写法），
    /// 免得去拿展开器里的控件——那种控件在自己的名字作用域里，
    /// 页面构造完成时引用还是 null，改设置会静默失效。
    /// </remarks>
    [JsonIgnore]
    public int TextColorModeIndex
    {
        get => (int)TextColorMode;
        set => TextColorModeRaw = (UltraCodeTextColorMode)Math.Clamp(value, 0, 2);
    }

    /// <summary>是否在用自定义颜色。设置页据此决定要不要放出取色器。</summary>
    [JsonIgnore]
    public bool IsCustomTextColor => TextColorMode == UltraCodeTextColorMode.Custom;

    /// <summary>描边能不能调。自适应模式下描边自动关闭。</summary>
    [JsonIgnore]
    public bool TextHaloAvailable => TextColorMode != UltraCodeTextColorMode.Auto;

    /// <summary>描边强度能不能调。自适应模式下描边自动关闭。</summary>
    [JsonIgnore]
    public bool CanAdjustTextHalo => TextHaloEnabled && TextHaloAvailable;

    /// <summary>
    /// 自定义的提醒文字颜色。
    /// </summary>
    /// <remarks>
    /// 默认白色。原来只有自动选色，深色主题色下会选到接近黑的一档，
    /// 彩带（高亮的像素带）从文字后面飘过时字和背景亮度太接近，读不出来。
    /// 存盘用的是 ClassIsland 自己的 <see cref="ColorHexJsonConverter"/>，
    /// 所以在 options.json 里就是一个 <c>#RRGGBBAA</c> 字符串。
    /// </remarks>
    [ObservableProperty]
    [property: JsonConverter(typeof(ColorHexJsonConverter))]
    private Color _customTextColor = Color.FromRgb(0xFF, 0xFF, 0xFF);

    /// <summary>
    /// 是否给提醒文字加一圈反色描边。
    /// </summary>
    /// <remarks>
    /// 像素场里同时有接近白的高光和压得很暗的格子，单靠一支文字色没法两边都压住。
    /// 描边取文字色的反相那一侧，在字的边缘硬造对比，与彩带当前飘到哪一段无关。
    /// </remarks>
    [ObservableProperty] private bool _textHaloEnabled = true;

    /// <summary>描边强度。同时影响描边的不透明度和扩散宽度。</summary>
    [ObservableProperty] private double _textHaloStrength = 0.85;

    /// <summary>描边效果实例。XAML 里直接绑这个，关掉描边时返回 null。</summary>
    /// <remarks>
    /// 实例只建一次，之后只改属性——Avalonia 的 Effect 属性变化会触发重建图层，
    /// 换实例反而会让已经绑定好的地方拿不到新对象。
    /// </remarks>
    private readonly DropShadowEffect _textHaloEffect = new()
    {
        OffsetX = 0,
        OffsetY = 0,
        BlurRadius = 3.6,
        Color = Colors.Black,
        Opacity = 0.85
    };

    private readonly SolidColorBrush _previewTextBrush = new(Color.FromRgb(0x2E, 0x1F, 0x40));
    private readonly SolidColorBrush _previewSecondaryTextBrush = new(Color.FromArgb(0xC4, 0x2E, 0x1F, 0x40));
    private readonly SolidColorBrush _previewAccentBrush = new(Color.FromRgb(0x9C, 0x78, 0xC0));

    /// <summary>
    /// 描边效果。关掉描边时为 null。
    /// </summary>
    /// <remarks>
    /// 自适应模式下描边自动关闭：同一段文字里会同时出现近黑和近白两种笔画，
    /// 一支描边色没法同时服务两边——亮字配暗描边看得清，黑字配暗描边等于没描。
    /// </remarks>
    [JsonIgnore]
    public IEffect? TextEffect =>
        TextHaloEnabled && TextHaloAvailable ? _textHaloEffect : null;

    /// <summary>设置页预览里正文文字的画笔。</summary>
    [JsonIgnore]
    public IBrush PreviewTextBrush => _previewTextBrush;

    /// <summary>设置页预览里次级文字的画笔。</summary>
    [JsonIgnore]
    public IBrush PreviewSecondaryTextBrush => _previewSecondaryTextBrush;

    /// <summary>设置页「主题色」预设旁边那颗色块。</summary>
    [JsonIgnore]
    public IBrush PreviewAccentBrush => _previewAccentBrush;

    /// <summary>自定义文字颜色的十六进制读法，设置页里显示用。</summary>
    [JsonIgnore]
    public string CustomTextColorHex => $"#{CustomTextColor.R:X2}{CustomTextColor.G:X2}{CustomTextColor.B:X2}";

    /// <summary>设置页预览下方的对比度读数。</summary>
    [JsonIgnore]
    public string ForegroundContrastSummary { get; private set; } = "对比度 -";

    #endregion

    #region 像素场

    /// <summary>单个像素格边长（逻辑像素）。调大 = 颗粒更粗。</summary>
    [ObservableProperty] private double _cellSize = 6;

    /// <summary>流动速度倍率。1.0 是原速，越大流得越快。</summary>
    [ObservableProperty] private double _flowSpeed = 1.0;

    /// <summary>倒计时是否用彩带长度递减来表达剩余时间。</summary>
    [ObservableProperty] private bool _countdownDrain = true;

    #endregion

    /// <summary>任何影响配色的参数变化时触发，用于让调色板重算。</summary>
    public static event EventHandler? PaletteInvalidated;

    partial void OnSaturationChanged(double value) => InvalidatePalette();
    partial void OnContrastChanged(double value) => InvalidatePalette();
    partial void OnBrightnessChanged(double value) => InvalidatePalette();
    partial void OnCustomTextColorChanged(Color value)
    {
        OnPropertyChanged(nameof(CustomTextColorHex));
        InvalidatePalette();
    }

    partial void OnTextHaloEnabledChanged(bool value) => OnPropertyChanged(nameof(TextEffect));
    partial void OnTextHaloStrengthChanged(double value) => RefreshTextHalo();

    private void InvalidatePalette()
    {
        PaletteInvalidated?.Invoke(this, EventArgs.Empty);
        Save();
    }

    /// <summary>
    /// 把调色板算出来的文字色 / 描边色同步到描边效果和设置页预览上。
    /// </summary>
    /// <remarks>
    /// 由 <see cref="UltraCodePalette.ForegroundApplied"/> 触发：主题色、取色微调、
    /// 自定义文字颜色任何一项变了都会走到这里。预览画笔是实例就地改色，
    /// 所以不用发通知，Avalonia 自己会重绘。
    /// </remarks>
    public void RefreshTextHalo()
    {
        var foreground = UltraCodePalette.ForegroundColor;
        var strength = Math.Clamp(TextHaloStrength, 0.05, 1.0);

        _textHaloEffect.Color = UltraCodePalette.ShadowColor;
        _textHaloEffect.Opacity = strength;
        _textHaloEffect.BlurRadius = 1.5 + strength * 2.5;

        _previewTextBrush.Color = Color.FromArgb(0xFF, foreground.R, foreground.G, foreground.B);
        _previewSecondaryTextBrush.Color = Color.FromArgb(0xC4, foreground.R, foreground.G, foreground.B);
        _previewAccentBrush.Color = UltraCodePalette.Accent;

        var summary = BuildContrastSummary();
        if (summary != ForegroundContrastSummary)
        {
            ForegroundContrastSummary = summary;
            OnPropertyChanged(nameof(ForegroundContrastSummary));
        }
    }

    private static string BuildContrastSummary()
    {
        if (UltraCodeOptions.Current.TextColorMode == UltraCodeTextColorMode.Auto)
        {
            return $"自适应：色带上 {UltraCodePalette.OnAccentContrastRatio:0.0}:1，"
                   + $"底色上 {UltraCodePalette.OnBackgroundContrastRatio:0.0}:1";
        }

        var ratio = UltraCodePalette.ForegroundContrastRatio;
        var worst = UltraCodePalette.ForegroundWorstContrastRatio;
        var text = $"正文对比度 {ratio:0.0}:1";
        if (worst > 0 && worst < ratio - 0.2)
        {
            text += $"，彩带最不利处 {worst:0.0}:1";
        }

        if (ratio < 3.0)
        {
            text += " · 偏低，建议开描边或换色";
        }

        return text;
    }

    /// <summary>恢复全部默认值。</summary>
    public void Reset()
    {
        AnimationOpacity = 0.92;
        PixelIntensity = 1.95;
        Saturation = 3.0;
        Contrast = 1.45;
        Brightness = 0.07;
        TextColorModeRaw = UltraCodeTextColorMode.Auto;
        CustomTextColor = Color.FromRgb(0xFF, 0xFF, 0xFF);
        TextHaloEnabled = true;
        TextHaloStrength = 0.85;
        CellSize = 6;
        FlowSpeed = 1.0;
        CountdownDrain = true;
        RefreshTextHalo();
    }

    #region 读写

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    /// <summary>由插件入口调用，指定配置文件位置并载入已有设置。</summary>
    public static void Initialize(string pluginConfigFolder)
    {
        _configPath = Path.Combine(pluginConfigFolder, "options.json");
        UltraCodeOptions? loaded = null;
        try
        {
            if (File.Exists(_configPath))
            {
                loaded = JsonSerializer.Deserialize<UltraCodeOptions>(File.ReadAllText(_configPath), JsonOptions);
            }
        }
        catch (Exception)
        {
            // 配置坏了就用默认值，不要因为一个 json 拦住整个插件。
            loaded = null;
        }

        if (loaded is not null)
        {
            Current = loaded;

            // 老配置里只有「使用自定义文字颜色」这个开关，按它迁到三态。
            if (Current.TextColorModeRaw is null)
            {
                Current.TextColorModeRaw = Current.UseCustomTextColor
                    ? UltraCodeTextColorMode.Custom
                    : UltraCodeTextColorMode.Solid;
            }
        }
        else
        {
            // 全新安装：默认自适应。
            Current.TextColorModeRaw = UltraCodeTextColorMode.Auto;
        }

        // 任何一项改动都落盘。设置页里拖滑块是高频操作，但写的是几百字节，可以接受。
        Current.PropertyChanged += (_, _) => Current.Save();

        // 调色板每次刷新都会把文字色 / 描边色重算一遍，预览和描边跟着走。
        UltraCodePalette.ForegroundApplied += (_, _) => Current.RefreshTextHalo();

        Current.RefreshTextHalo();
        PaletteInvalidated?.Invoke(Current, EventArgs.Empty);
    }

    public void Save()
    {
        if (_configPath is null)
        {
            return;
        }

        try
        {
            var dir = Path.GetDirectoryName(_configPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllText(_configPath, JsonSerializer.Serialize(this, JsonOptions));
        }
        catch (Exception)
        {
            // 存不上就算了，下次再存。
        }
    }

    #endregion
}
