using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ClassIsland.Core.Controls.NotificationTemplates;
using ClassIsland.Core.Models.Notification.Templates;

namespace ClassIsland.UltraCodeShared;

internal sealed class UltraCodeRollingText : IDisposable
{
    private readonly Canvas _viewport;
    private readonly SolidColorBrush _onAccent = new();
    private readonly SolidColorBrush _onBackground = new();
    private readonly List<IDisposable> _bindings = new();
    private readonly AdornerLayer _accentLayer;
    private readonly AdornerLayer _backgroundLayer;
    private readonly TextCopy _accentText;
    private readonly TextCopy _backgroundText;
    private readonly double _alpha;
    private IDisposable? _sourceForeground;
    private Rect _ribbon;
    private Size _size;

    private UltraCodeRollingText(TextBlock source, Canvas viewport, double alpha)
    {
        _viewport = viewport;
        _alpha = alpha;
        _backgroundLayer = CreateLayer();
        _accentLayer = CreateLayer();
        _backgroundText = CreateText(source, _onBackground);
        _accentText = CreateText(source, _onAccent);
    }

    internal bool IsAttached { get; private set; }

    internal static Canvas? GetViewport(TextBlock block)
    {
        if (block.Name == "Description" &&
            block.GetVisualParent() is Canvas { Name: "RootCanvas" } viewport &&
            viewport.FindAncestorOfType<RollingTextTemplate>()?.DataContext is RollingTextTemplateData data &&
            data.Duration > TimeSpan.Zero)
        {
            return viewport;
        }

        return null;
    }

    internal static bool IsCopy(TextBlock block) => block is TextCopy;

    internal static UltraCodeRollingText Attach(TextBlock source, Canvas viewport, double alpha)
    {
        var rolling = new UltraCodeRollingText(source, viewport, alpha);
        try
        {
            rolling.AddLayer(rolling._backgroundLayer, rolling._backgroundText, source);
            rolling.AddLayer(rolling._accentLayer, rolling._accentText, source);
            // Adorner 在合成线程上继承原文字的变换，两份文字随宿主动画一起滚动。
            // 只盖住前景色，保留宿主仍在使用的排版和动画。
            rolling._sourceForeground = source.SetValue(TextBlock.ForegroundProperty, Brushes.Transparent, BindingPriority.Animation);
            rolling.IsAttached = true;
            viewport.DetachedFromVisualTree += rolling.OnViewportDetached;
            return rolling;
        }
        catch
        {
            rolling.Dispose();
            throw;
        }
    }

    internal void Update(Panel panel, double lo, double hi)
    {
        _onAccent.Color = UltraCodeBrushes.ScaleAlpha(UltraCodePalette.OnAccentColor, _alpha);
        _onBackground.Color = UltraCodeBrushes.ScaleAlpha(UltraCodePalette.OnBackgroundColor, _alpha);

        var size = _viewport.Bounds.Size;
        if (size.Width <= 0 || size.Height <= 0 || _viewport.TransformToVisual(panel) is not { } toPanel ||
            !toPanel.TryInvert(out var transform))
        {
            return;
        }

        var x0 = transform.Transform(new Point(lo, 0)).X;
        var x1 = transform.Transform(new Point(hi, 0)).X;
        var start = Math.Clamp(Math.Min(x0, x1), 0, size.Width);
        var end = hi > lo ? Math.Clamp(Math.Max(x0, x1), 0, size.Width) : start;
        var ribbon = new Rect(start, 0, end - start, size.Height);
        if (_ribbon == ribbon && _size == size)
        {
            return;
        }

        _ribbon = ribbon;
        _size = size;
        _accentLayer.Clip = new RectangleGeometry(ribbon);
        _backgroundLayer.Clip = ribbon.Width == 0
            ? new RectangleGeometry(new Rect(size))
            : new GeometryGroup
            {
                Children =
                {
                    new RectangleGeometry(new Rect(0, 0, ribbon.Left, size.Height)),
                    new RectangleGeometry(new Rect(ribbon.Right, 0, size.Width - ribbon.Right, size.Height))
                }
            };
    }

    private TextCopy CreateText(TextBlock source, IBrush brush)
    {
        var text = new TextCopy { Foreground = brush };
        AutomationProperties.SetAccessibilityView(text, AccessibilityView.Raw);
        _bindings.Add(text.Bind(TextBlock.TextProperty, source.GetObservable(TextBlock.TextProperty)));
        _bindings.Add(text.Bind(TextBlock.FontSizeProperty, source.GetObservable(TextBlock.FontSizeProperty)));
        _bindings.Add(text.Bind(TextBlock.FontFamilyProperty, source.GetObservable(TextBlock.FontFamilyProperty)));
        _bindings.Add(text.Bind(TextBlock.FontStyleProperty, source.GetObservable(TextBlock.FontStyleProperty)));
        _bindings.Add(text.Bind(TextBlock.FontStretchProperty, source.GetObservable(TextBlock.FontStretchProperty)));
        _bindings.Add(text.Bind(TextBlock.FontWeightProperty, source.GetObservable(TextBlock.FontWeightProperty)));
        _bindings.Add(text.Bind(TextBlock.LetterSpacingProperty, source.GetObservable(TextBlock.LetterSpacingProperty)));
        _bindings.Add(text.Bind(TextBlock.PaddingProperty, source.GetObservable(TextBlock.PaddingProperty)));
        AdornerLayer.SetIsClipEnabled(text, false);
        return text;
    }

    private static AdornerLayer CreateLayer() => new()
    {
        IsHitTestVisible = false,
        Clip = new RectangleGeometry()
    };

    private void AddLayer(AdornerLayer layer, TextCopy text, TextBlock source)
    {
        _viewport.Children.Add(layer);
        layer.Children.Add(text);
        // 等绘制副本进入合成树后再关联原文字。
        AdornerLayer.SetAdornedElement(text, source);
    }

    private void OnViewportDetached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        IsAttached = false;
        // 等 Avalonia 遍历完 Canvas 子节点再移除绘制层。
        Dispatcher.UIThread.Post(Dispose);
    }

    public void Dispose()
    {
        IsAttached = false;
        _viewport.DetachedFromVisualTree -= OnViewportDetached;
        RemoveLayer(_backgroundLayer, _backgroundText);
        RemoveLayer(_accentLayer, _accentText);
        _sourceForeground?.Dispose();
        _sourceForeground = null;
        foreach (var binding in _bindings)
        {
            binding.Dispose();
        }

        _bindings.Clear();
    }

    private void RemoveLayer(AdornerLayer layer, TextCopy text)
    {
        AdornerLayer.SetAdornedElement(text, null);
        _viewport.Children.Remove(layer);
    }

    private sealed class TextCopy : TextBlock
    {
        protected override Type StyleKeyOverride => typeof(TextBlock);
    }
}
