using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using ClassIsland.Core.Abstractions.Controls;
using ClassIsland.Core.Attributes;
using ClassIsland.UltraCodeShared;

namespace ClassIsland.UltraCode.Views;

/// <summary>
/// UltraCode 动画的设置页。出现在「应用设置」左侧列表里。
/// </summary>
[SettingsPageInfo("gordon.ultracode", "像素流动", "", "")]
public partial class UltraCodeSettingsPage : SettingsPageBase
{
    /// <summary>绑定用。滑块直接改这个全局实例，改完立刻生效。</summary>
    public UltraCodeOptions Options => UltraCodeOptions.Current;

    public UltraCodeSettingsPage()
    {
        DataContext = this;
        InitializeComponent();
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    private void OnResetClicked(object? sender, RoutedEventArgs e)
    {
        UltraCodeOptions.Current.Reset();
        UltraCodePalette.Invalidate();
    }

    /// <summary>
    /// 预设颜色按钮。Tag 里是 <c>#RRGGBBAA</c>，或者 <c>accent</c> 表示当前主题色。
    /// </summary>
    private void OnPresetColorClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string preset })
        {
            return;
        }

        Color color;
        if (preset == "accent")
        {
            color = UltraCodePalette.Accent;
        }
        else if (!Color.TryParse(preset, out color))
        {
            return;
        }

        // 点预设就说明用户想把文字色交给自定义，顺手把取色方式切过去，免得点了没反应。
        UltraCodeOptions.Current.TextColorModeRaw = UltraCodeTextColorMode.Custom;
        UltraCodeOptions.Current.CustomTextColor = color;
    }

    private void OnPreviewLoaded(object? sender, RoutedEventArgs e)
    {
        if (sender is UltraCodeField field)
        {
            field.IsOpened = true;
        }
    }

    private void OnPreviewUnloaded(object? sender, RoutedEventArgs e)
    {
        if (sender is UltraCodeField field)
        {
            field.IsOpened = false;
        }
    }
}
