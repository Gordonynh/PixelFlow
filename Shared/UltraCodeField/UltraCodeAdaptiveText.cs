using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace ClassIsland.UltraCodeShared;

/// <summary>
/// 自适应提醒文字颜色的引擎。
/// </summary>
/// <remarks>
/// <b>要解决的问题</b>：提醒文字是宿主画的，插件只能通过继承属性
/// <see cref="TextElement.Foreground"/> 间接影响它的颜色。而色带（强调色）的边界
/// 会随倒计时收边、入场揭示动画移动，同一条文字常常一半压在色带上、一半压在暗背景上。
/// <para/>
/// <b>为什么不能只换一支画笔</b>：Avalonia 画渐变前景时，渐变坐标用的是
/// <b>每个 glyph run 自己的 Bounds</b>（<c>ShapedTextRun.Draw</c> 会先
/// <c>PushTransform(translation(origin))</c>，再 <c>DrawGlyphRun</c>）。
/// 一支渐变画笔套在整条文字上，每一段 run 都会各自从 0 到 1 铺一遍，
/// 切出来的边界会跟真实色带边界对不上。
/// <para/>
/// <b>做法</b>：给每一段文字单独挂一支画笔，按它在色带里的实际位置算出
/// 这支画笔的硬边偏移。之后每帧只改画笔自己的渐变参数，
/// <b>不改 <see cref="TextElement.Foreground"/> 的值</b>——所以不会触发文本重新布局。
/// </remarks>
public static class UltraCodeAdaptiveText
{
    private static readonly ConditionalWeakTable<UltraCodeField, LayerState> States = new();

    /// <summary>
    /// 硬边渐变的过渡宽度（相对整段文字的宽度）。
    /// </summary>
    /// <remarks>
    /// 用两个相距一点点的 start/end 而不是「同一个点的 start=end」，
    /// 是为了绕开 Skia 的零长度渐变退化。0.001 大约是亚像素，肉眼看就是硬边。
    /// </remarks>
    private const double EdgeEpsilon = 0.001;

    /// <summary>
    /// 由 <see cref="UltraCodeField"/> 在动画帧里调用，公布强调色覆盖的区间。
    /// </summary>
    /// <param name="field">像素场实例（它的坐标系就是那一层面板的坐标系）。</param>
    /// <param name="lo">强调色区间的左沿。</param>
    /// <param name="hi">强调色区间的右沿。</param>
    /// <param name="hasDrain">是否处在倒计时收边模式。</param>
    public static void Update(UltraCodeField field, double lo, double hi, bool hasDrain)
    {
        try
        {
            UpdateCore(field, lo, hi);
        }
        catch (Exception)
        {
            // 自适应只是锦上添花，出错就退回单色，绝不能把宿主的 UI 线程带崩。
        }
    }

    private static void UpdateCore(UltraCodeField field, double lo, double hi)
    {
        if (UltraCodeTuning.Current.TextColorMode != UltraCodeTextColorMode.Auto)
        {
            // 不在自适应模式：把之前接管过的文字还原回去。
            Restore(field);
            return;
        }

        var state = States.GetValue(field, _ => new LayerState());

        // 像素场和文字在同一层面板里，所以「像素场的坐标系」就是「换算的终点」。
        var panel = field.FindAncestorOfType<Panel>();
        if (panel is null)
        {
            Restore(state);
            return;
        }

        var live = new List<LiveSegment>();
        var liveIcons = new List<LiveIcon>();
        var liveRolling = new Dictionary<TextBlock, Canvas>(ReferenceEqualityComparer.Instance);
        foreach (var node in panel.GetVisualDescendants())
        {
            if (node is TextBlock block)
            {
                if (UltraCodeRollingText.GetViewport(block) is { } viewport)
                {
                    liveRolling.Add(block, viewport);
                }
                else if (!UltraCodeRollingText.IsCopy(block))
                {
                    Collect(block, panel, live);
                }

                continue;
            }

            if (node is Control control && IsIconLike(control))
            {
                CollectIcon(control, panel, liveIcons);
            }
        }

        // 新出现的文字接管过来，不再出现的还原回去。
        var owners = new HashSet<AvaloniaObject>(ReferenceEqualityComparer.Instance);
        foreach (var item in live)
        {
            owners.Add(item.Owner);
            if (!state.Segments.ContainsKey(item.Owner))
            {
                Adopt(item, state);
            }
        }

        foreach (var owner in state.Segments.Keys.ToList())
        {
            if (!owners.Contains(owner))
            {
                Restore(state, owner);
            }
        }

        // 更新每一段的画笔：只看它相对色带边界的位置。
        foreach (var item in live)
        {
            if (state.Segments.TryGetValue(item.Owner, out var segment))
            {
                Apply(segment, item.X0, item.X1, lo, hi);
            }
        }

        // 滚动文字的屏幕位置由合成线程推进，两个固定裁剪区跟随色带边界。
        foreach (var block in state.Rolling.Keys.ToList())
        {
            if (!liveRolling.ContainsKey(block) || !state.Rolling[block].IsAttached)
            {
                RestoreRolling(state, block);
            }
        }

        foreach (var (block, viewport) in liveRolling)
        {
            if (!state.Rolling.TryGetValue(block, out var rolling))
            {
                rolling = UltraCodeRollingText.Attach(block, viewport, DetectLevel(block));
                state.Rolling.Add(block, rolling);
            }

            rolling.Update(panel, lo, hi);
        }

        // 图标同理：跟着所在位置取近黑 / 近白。
        var iconOwners = new HashSet<Control>(ReferenceEqualityComparer.Instance);
        foreach (var item in liveIcons)
        {
            iconOwners.Add(item.Owner);
            if (!state.Icons.ContainsKey(item.Owner))
            {
                AdoptIcon(item, state);
            }
        }

        foreach (var owner in state.Icons.Keys.ToList())
        {
            if (!iconOwners.Contains(owner))
            {
                RestoreIcon(state, owner);
            }
        }

        foreach (var item in liveIcons)
        {
            if (state.Icons.TryGetValue(item.Owner, out var icon))
            {
                ApplyIcon(icon, item.X0, item.X1, lo, hi);
            }
        }
    }

    #region 收集文字段

    /// <summary>一段待着色的文字。</summary>
    private readonly record struct LiveSegment(AvaloniaObject Owner, TextBlock Block, double X0, double X1);

    private static void Collect(TextBlock block, Panel panel, List<LiveSegment> output)
    {
        var matrix = UltraCodeGeometry.BuildTransform(block, panel);
        if (matrix is null)
        {
            return;
        }

        var transform = matrix.Value;

        var inlines = block.Inlines;
        if (inlines is { Count: > 0 })
        {
            // 有 inline 的：逐个 inline 单独着色。
            // 宿主的倒计时「距上课还剩 107 秒」就是这样一个 TextBlock 里的 5 个 inline，
            // 不拆开的话「107」会整块同色。
            var offset = 0;
            foreach (var inline in inlines)
            {
                var length = GetInlineLength(inline);
                if (inline is Run run && length > 0)
                {
                    var (x0, x1) = GetTextInterval(block, offset, length);
                    if (x1 > x0)
                    {
                        output.Add(new LiveSegment(
                            run,
                            block,
                            transform.Transform(new Point(x0, 0)).X,
                            transform.Transform(new Point(x1, 0)).X));
                    }
                }

                offset += length;
            }

            return;
        }

        // 纯 Text 的 TextBlock：整段当作一段。
        var text = block.Text;
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var (bx0, bx1) = GetTextInterval(block, 0, text!.Length);
        if (bx1 > bx0)
        {
            output.Add(new LiveSegment(
                block,
                block,
                transform.Transform(new Point(bx0, 0)).X,
                transform.Transform(new Point(bx1, 0)).X));
        }
    }

    /// <summary>一段待着色的图标。</summary>
    private readonly record struct LiveIcon(Control Owner, double X0, double X1);

    /// <summary>
    /// 判断一个控件是不是「用前景色上色的图标」。
    /// </summary>
    /// <remarks>
    /// 只认叶子控件：容器上设前景色会连累它继承给子控件，把整棵子树的颜色都改掉。
    /// <para/>
    /// 类型名里带 Icon 的基本就是图标（PathIcon / FontIcon / SymbolIcon / IconSourceElement 之类），
    /// 这里不写死具体类型，免得宿主换一套图标控件就失效。
    /// </remarks>
    private static bool IsIconLike(Control control)
    {
        if (control.GetVisualChildren().Any())
        {
            return false;
        }

        return control.GetType().Name.Contains("Icon", StringComparison.Ordinal);
    }

    private static void CollectIcon(Control control, Panel panel, List<LiveIcon> output)
    {
        var matrix = UltraCodeGeometry.BuildTransform(control, panel);
        if (matrix is null)
        {
            return;
        }

        var transform = matrix.Value;
        var x0 = transform.Transform(new Point(0, 0)).X;
        var x1 = transform.Transform(new Point(control.Bounds.Width, 0)).X;
        if (x1 > x0)
        {
            output.Add(new LiveIcon(control, x0, x1));
        }
    }

    /// <summary>inline 在文本源里占多少个字符。</summary>
    private static int GetInlineLength(Inline inline) => inline switch
    {
        Run run => run.Text?.Length ?? 0,
        InlineUIContainer => 1,
        _ => 0
    };

    /// <summary>
    /// 取一段文字在 TextBlock 局部坐标系里的水平区间。
    /// </summary>
    /// <remarks>
    /// 用公开的 <see cref="Avalonia.Media.TextFormatting.TextLayout.HitTestTextPosition"/>
    /// 逐字符问位置，再把布局坐标换算成控件坐标（布局是画在 Padding 里的）。
    /// </remarks>
    private static (double X0, double X1) GetTextInterval(TextBlock block, int offset, int length)
    {
        var layout = block.TextLayout;
        var first = layout.HitTestTextPosition(offset);
        var last = layout.HitTestTextPosition(offset + length - 1);
        var padding = block.Padding.Left;
        return (first.X + padding, last.Right + padding);
    }

    #endregion

    #region 接管与还原

    private sealed class LayerState
    {
        public Dictionary<AvaloniaObject, Segment> Segments { get; } =
            new(ReferenceEqualityComparer.Instance);

        public Dictionary<Control, IconSegment> Icons { get; } =
            new(ReferenceEqualityComparer.Instance);

        public Dictionary<TextBlock, UltraCodeRollingText> Rolling { get; } =
            new(ReferenceEqualityComparer.Instance);
    }

    private sealed class IconSegment
    {
        public required Control Owner { get; init; }

        public required SolidColorBrush Brush { get; init; }

        /// <summary>文字层级对应的不透明度系数。</summary>
        public double Alpha { get; init; } = 1.0;

        /// <summary>接管之前它自己的局部前景值。</summary>
        public object? Original { get; init; }

        /// <summary>接管之前它自己有没有局部前景值。</summary>
        public bool HadOriginal { get; init; }
    }

    private static void AdoptIcon(LiveIcon item, LayerState state)
    {
        var owner = item.Owner;
        var baseValue = owner.GetBaseValue(TextElement.ForegroundProperty);
        var hadOriginal = baseValue.HasValue;
        var original = baseValue.HasValue ? baseValue.Value : null;

        var brush = new SolidColorBrush(Colors.White);
        owner.SetValue(TextElement.ForegroundProperty, brush);

        state.Icons[owner] = new IconSegment
        {
            Owner = owner,
            Brush = brush,
            Alpha = DetectLevel(owner),
            Original = original,
            HadOriginal = hadOriginal
        };
    }

    private static void RestoreIcon(LayerState state, Control owner)
    {
        if (!state.Icons.Remove(owner, out var segment))
        {
            return;
        }

        if (segment.HadOriginal)
        {
            owner.SetValue(TextElement.ForegroundProperty, segment.Original);
        }
        else
        {
            owner.ClearValue(TextElement.ForegroundProperty);
        }
    }

    private static void ApplyIcon(IconSegment segment, double x0, double x1, double lo, double hi)
    {
        // 图标只有二十来像素宽，按中心点判一边即可——
        // 把一个图标切成两半颜色反而难看。
        var middle = (x0 + x1) * 0.5;
        var onAccent = middle >= lo && middle <= hi;
        var color = onAccent ? UltraCodePalette.OnAccentColor : UltraCodePalette.OnBackgroundColor;
        segment.Brush.Color = UltraCodeBrushes.ScaleAlpha(color, segment.Alpha);
    }

    private sealed class Segment
    {
        public required AvaloniaObject Owner { get; init; }

        public required TextBlock Block { get; init; }

        public required LinearGradientBrush Brush { get; init; }

        /// <summary>文字层级对应的不透明度系数（正文 1.0，次级 0xC4，三级 0x99）。</summary>
        public double Alpha { get; init; } = 1.0;

        /// <summary>接管之前它自己的局部前景值。</summary>
        public object? Original { get; init; }

        /// <summary>接管之前它自己有没有局部前景值。</summary>
        public bool HadOriginal { get; init; }
    }

    private static void Adopt(LiveSegment item, LayerState state)
    {
        var owner = item.Owner;

        // GetBaseValue 只看本地值，不看继承来的那个——正好是「接管之前它自己有没有设过前景色」。
        var baseValue = owner.GetBaseValue(TextElement.ForegroundProperty);
        var hadOriginal = baseValue.HasValue;
        var original = baseValue.HasValue ? baseValue.Value : null;

        var brush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
            SpreadMethod = GradientSpreadMethod.Pad
        };
        brush.GradientStops.Add(new GradientStop(Colors.Black, 0));
        brush.GradientStops.Add(new GradientStop(Colors.White, 1));

        owner.SetValue(TextElement.ForegroundProperty, brush);

        // TextBlock 把每个 run 的画笔烤进了排版结果里，光改属性不会立刻生效，
        // 必须让它重新排一次版（OnMeasureInvalidated 会把 _textRuns 清掉重建）。
        item.Block.InvalidateMeasure();

        state.Segments[owner] = new Segment
        {
            Owner = owner,
            Block = item.Block,
            Brush = brush,
            Alpha = DetectLevel(owner),
            Original = original,
            HadOriginal = hadOriginal
        };
    }

    private static void Restore(UltraCodeField field)
    {
        if (States.TryGetValue(field, out var state))
        {
            Restore(state);
        }
    }

    private static void Restore(LayerState state)
    {
        foreach (var owner in state.Segments.Keys.ToList())
        {
            Restore(state, owner);
        }

        foreach (var owner in state.Icons.Keys.ToList())
        {
            RestoreIcon(state, owner);
        }

        foreach (var block in state.Rolling.Keys.ToList())
        {
            RestoreRolling(state, block);
        }
    }

    private static void RestoreRolling(LayerState state, TextBlock block)
    {
        if (state.Rolling.Remove(block, out var rolling))
        {
            rolling.Dispose();
        }
    }

    private static void Restore(LayerState state, AvaloniaObject owner)
    {
        if (!state.Segments.Remove(owner, out var segment))
        {
            return;
        }

        if (segment.HadOriginal)
        {
            owner.SetValue(TextElement.ForegroundProperty, segment.Original);
        }
        else
        {
            owner.ClearValue(TextElement.ForegroundProperty);
        }

        segment.Block.InvalidateMeasure();
    }

    /// <summary>
    /// 判定这段文字原本是第几级（正文 / 次级 / 三级）。
    /// </summary>
    /// <remarks>
    /// 宿主用 <c>l-instructive</c> / <c>l-secondary</c> 这些 class 设前景色，
    /// 落到我们插件的画笔上。接管之前先读一次继承值，就能知道它原本的层级，
    /// 自适应之后按同一比例缩放不透明度，层级关系不会丢。
    /// </remarks>
    private static double DetectLevel(AvaloniaObject owner)
    {
        var brush = owner.GetValue(TextElement.ForegroundProperty);
        if (ReferenceEquals(brush, UltraCodeBrushes.Secondary))
        {
            return 0xC4 / 255.0;
        }

        if (ReferenceEquals(brush, UltraCodeBrushes.Tertiary))
        {
            return 0x99 / 255.0;
        }

        return 1.0;
    }

    #endregion

    #region 上色

    private static void Apply(Segment segment, double x0, double x1, double lo, double hi)
    {
        var accent = UltraCodePalette.OnAccentColor;
        var background = UltraCodePalette.OnBackgroundColor;
        var alpha = segment.Alpha;

        Color stop0;
        Color stop1;
        double start;
        double end;

        var outside = x1 <= lo || x0 >= hi;
        var inside = x0 >= lo && x1 <= hi;

        if (outside)
        {
            // 整段都在色带外：一种颜色铺满。
            stop0 = stop1 = UltraCodeBrushes.ScaleAlpha(background, alpha);
            start = 0;
            end = 1;
        }
        else if (inside)
        {
            // 整段都在色带里：另一种颜色铺满。
            stop0 = stop1 = UltraCodeBrushes.ScaleAlpha(accent, alpha);
            start = 0;
            end = 1;
        }
        else
        {
            // 跨边界：切在离这段文字中点更近的那条边上。
            var middle = (x0 + x1) * 0.5;
            double edge;
            bool accentOnRight;
            if (middle < lo)
            {
                edge = lo;
                accentOnRight = true;
            }
            else
            {
                edge = hi;
                accentOnRight = false;
            }

            var t = Math.Clamp((edge - x0) / Math.Max(1e-6, x1 - x0), -2.0, 3.0);

            // Avalonia 的渐变方向恒为 start→end，stop0 在左、stop1 在右。
            if (accentOnRight)
            {
                stop0 = UltraCodeBrushes.ScaleAlpha(background, alpha);
                stop1 = UltraCodeBrushes.ScaleAlpha(accent, alpha);
            }
            else
            {
                stop0 = UltraCodeBrushes.ScaleAlpha(accent, alpha);
                stop1 = UltraCodeBrushes.ScaleAlpha(background, alpha);
            }

            start = t;
            end = t + EdgeEpsilon;
        }

        // 只改画笔自己，不动 Foreground 属性值——所以不会触发文本重新布局。
        segment.Brush.GradientStops[0].Color = stop0;
        segment.Brush.GradientStops[1].Color = stop1;
        segment.Brush.StartPoint = new RelativePoint(start, 0, RelativeUnit.Relative);
        segment.Brush.EndPoint = new RelativePoint(end, 0, RelativeUnit.Relative);
    }

    #endregion

}
