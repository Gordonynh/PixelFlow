using System;
using System.Reflection;
using System.Runtime.Loader;
using ClassIsland.Core.Abstractions;
using ClassIsland.Core.Extensions.Registry;
using ClassIsland.Core.Models.XamlTheme;
using ClassIsland.UltraCodeShared;
using ClassIsland.UltraCode.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace ClassIsland.UltraCode;

/// <summary>
/// UltraCode 提醒动画插件入口。
/// </summary>
/// <remarks>
/// 往主题列表里挂一个内嵌的 XAML 主题，再注册一个设置页。
/// 主题里的模板引用了本程序集的 <c>UltraCodeField</c>，
/// 所以控件必须随插件一起编译，不能只发一份 axaml。
/// </remarks>
public class UltraCodePlugin : PluginBase
{
    private static readonly Assembly SelfAssembly = typeof(UltraCodePlugin).Assembly;

    public override void Initialize(HostBuilderContext context, IServiceCollection services)
    {
        EnsureAssemblyResolvable();

        // 动画参数存在插件配置目录，随插件走。
        UltraCodeOptions.Initialize(PluginConfigFolder);
        UltraCodeOptions.PaletteInvalidated += (_, _) => UltraCodePalette.Invalidate();

        // 本插件是这套参数的所有者，直接把可写的设置单例交给共享调色板。
        // 值日提醒和课后自动复原用 JsonTuningSource 读同一个 options.json，
        // 所以在这里拖滑块，那两个插件的动画也跟着变。
        UltraCodeTuning.Current = UltraCodeOptions.Current;

        // 自适应文字颜色：像素场每帧把强调色覆盖的区间公布出来，
        // 这里挂上切色引擎——压在色带上的笔画取近黑，压在底色上的取近白。
        UltraCodeField.AdaptiveTextHook = UltraCodeAdaptiveText.Update;

        services.AddXamlTheme(
            new Uri("avares://ClassIsland.UltraCode/Themes/Styles.axaml"),
            new ThemeManifest
            {
                Id = "gordon.ultracode",
                Name = "像素流动",
                Description = "仿 Claude Code UltraCode 的像素流动动画，替换提醒的遮罩层与正文层背景。"
                              + "配色跟随应用主题色，倒计时以彩带长度表示剩余时间，"
                              + "提醒文字可按底色自适应切色，也可自定义。",
                Author = "GordonYoung",
                Version = "1.3.0.0",
                Url = "https://github.com/Gordonynh/PixelFlow"
            });

        services.AddSettingsPage<UltraCodeSettingsPage>();
    }

    /// <summary>
    /// 让 <c>avares://ClassIsland.UltraCode/...</c> 能被解析到。
    /// </summary>
    /// <remarks>
    /// Avalonia 的资源加载器拿到 avares 的 authority 之后是用 <see cref="Assembly.Load(AssemblyName)"/>
    /// 去找程序集的，而这条路径走的是默认 <see cref="AssemblyLoadContext"/>；
    /// 插件却是被宿主用独立的 PluginLoadContext 加载的，默认上下文里根本没有这个程序集。
    /// 所以在默认上下文上挂一个解析回调，把本程序集交回去。
    /// </remarks>
    private static void EnsureAssemblyResolvable()
    {
        var selfName = SelfAssembly.GetName().Name;
        AssemblyLoadContext.Default.Resolving += (_, requested) =>
            requested.Name == selfName ? SelfAssembly : null;
    }
}
