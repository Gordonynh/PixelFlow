using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using ClassIsland.Core.Abstractions.Controls;
using ClassIsland.Core.Attributes;
using ClassIsland.UltraCodeShared;

namespace ClassIsland.UltraCode.Views;

/// <summary>
/// UltraCode 动画的设置页。出现在「应用设置」左侧列表里。
/// </summary>
[SettingsPageInfo("gordon.ultracode", "像素流动", "", "")]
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
}
