using System;
using Avalonia;
using Avalonia.Media;

namespace ClassIsland.UltraCodeShared;

/// <summary>
/// 提醒文字用的三支画笔（正文 / 次级 / 三级）。
/// </summary>
/// <remarks>
/// <b>为什么由插件自己持有实例，而不是按资源键去主题里找：</b><br/>
/// ClassIsland 是把 XAML 主题挂在主窗口内部的 <c>ResourceLoaderBorder</c> 上，
/// 而不是挂在 <see cref="Application.Styles"/> 上。也就是说
/// <c>Application.Current.TryFindResource("UltraCodeMaskForegroundBrush")</c>
/// <b>永远找不到</b>主题里定义的画笔——旧实现就是这么找的，于是每帧都拿不到实例、
/// 颜色一次都没写进去，提醒里始终是 XAML 上的兜底色。
/// <para/>
/// 现在改成：三支画笔在这里创建，主题 XAML 通过 <c>{x:Static}</c> 直接引用这三个实例，
/// 再用 <see cref="Publish"/> 把它们按原来的键名放进 <see cref="Application.Resources"/>，
/// 主题里那些 <c>StaticResource</c> 别名（TextFillColorPrimaryBrush 等）就能解析到同一批实例。
/// 调色板只需要改实例的 <c>Color</c>，所有引用方自动重绘。
/// </remarks>
public static class UltraCodeBrushes
{
    /// <summary>主题 XAML 用的资源键，和旧版保持一致。</summary>
    public const string PrimaryKey = "UltraCodeMaskForegroundBrush";

    /// <inheritdoc cref="PrimaryKey"/>
    public const string SecondaryKey = "UltraCodeMaskForegroundSecondaryBrush";

    /// <inheritdoc cref="PrimaryKey"/>
    public const string TertiaryKey = "UltraCodeMaskForegroundTertiaryBrush";

    /// <summary>正文文字。</summary>
    public static readonly SolidColorBrush Primary = new(Color.FromRgb(0x2E, 0x1F, 0x40));

    /// <summary>次级文字。</summary>
    public static readonly SolidColorBrush Secondary = new(Color.FromArgb(0xC4, 0x2E, 0x1F, 0x40));

    /// <summary>三级文字。</summary>
    public static readonly SolidColorBrush Tertiary = new(Color.FromArgb(0x99, 0x2E, 0x1F, 0x40));

    // 次级 / 三级文字相对主色文字的不透明度。自定义颜色带 alpha 时按同一比例缩放，
    // 用户调了透明文字，字号层级关系也还在。
    private static readonly double[] AlphaFactors = [1.0, 0xC4 / 255.0, 0x99 / 255.0];

    /// <summary>
    /// 按主文字色刷新三支画笔。
    /// </summary>
    /// <returns>是否已经成功把画笔放进 <see cref="Application.Resources"/>，供主题里的别名解析。</returns>
    public static bool Apply(Color color)
    {
        Primary.Color = color;
        Secondary.Color = ScaleAlpha(color, AlphaFactors[1]);
        Tertiary.Color = ScaleAlpha(color, AlphaFactors[2]);
        return Publish();
    }

    /// <summary>
    /// 把三支画笔按固定键名放进 <see cref="Application.Resources"/>。
    /// </summary>
    /// <remarks>
    /// 主题里的 <c>&lt;StaticResource x:Key="TextFillColorPrimaryBrush" ResourceKey="UltraCodeMaskForegroundBrush"/&gt;</c>
    /// 会顺着资源链一路找到这里。键名是插件私有的，放进应用级资源不会影响其它界面。
    /// 已经在位就不重复写，避免每次都触发全局资源变更通知。
    /// </remarks>
    public static bool Publish()
    {
        if (Application.Current is not { } app)
        {
            return false;
        }

        Put(app, PrimaryKey, Primary);
        Put(app, SecondaryKey, Secondary);
        Put(app, TertiaryKey, Tertiary);
        return true;
    }

    private static void Put(Application app, string key, SolidColorBrush brush)
    {
        if (app.Resources.TryGetResource(key, null, out var current) && ReferenceEquals(current, brush))
        {
            return;
        }

        app.Resources[key] = brush;
    }

    /// <summary>
    /// 按层级系数缩放颜色的不透明度。
    /// </summary>
    /// <remarks>
    /// 自适应切色时也要用同一套层级系数：次级、三级文字在色带内和色带外
    /// 都得按同一个比例保持明暗关系，否则「正文 / 次级」的分层就没了。
    /// </remarks>
    public static Color ScaleAlpha(Color color, double factor) => Color.FromArgb(
        (byte)Math.Clamp(Math.Round(color.A * factor), 0, 255), color.R, color.G, color.B);
}
