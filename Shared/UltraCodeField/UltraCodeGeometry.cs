using System.Collections.Generic;
using Avalonia;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace ClassIsland.UltraCodeShared;

/// <summary>
/// 视觉树坐标换算。
/// </summary>
/// <remarks>
/// 提醒文字是宿主画的，插件拿不到它的控件，只能自己算「这段文字在色带的哪一侧」。
/// 这里把某个视觉在自身局部坐标系里的点，换算到祖先的坐标系去。
/// <para/>
/// 依据 Avalonia 自己的两条规则：
/// <list type="bullet">
/// <item>
/// <see cref="Visual.Bounds"/> 是<b>相对父级原点</b>的矩形，父级的 Padding 已经算在里面
/// （<c>Decorator.ArrangeOverride</c> 传给子级的是 <c>new Rect(Padding.Left, Padding.Top, …)</c>），
/// 所以逐级累加 <c>Bounds.X/Y</c> 就能得到祖先坐标系下的位置。
/// </item>
/// <item>
/// <see cref="Visual.RenderTransform"/> 的合成公式是
/// <c>m = -translate(origin) * T * translate(origin)</c>，
/// 即围绕 <c>RenderTransformOrigin</c> 变换。遮罩层那个动画 <c>ScaleTransform</c> 就靠这一步带上。
/// </item>
/// </list>
/// </remarks>
public static class UltraCodeGeometry
{
    /// <summary>祖先链的最大层数，防止意外的环把遍历卡死。</summary>
    private const int MaxDepth = 64;

    /// <summary>
    /// 求出把 <paramref name="visual"/> 局部坐标映射到 <paramref name="ancestor"/> 局部坐标的矩阵。
    /// </summary>
    /// <returns>
    /// 映射矩阵。两个视觉不在同一条视觉树链上时返回 <c>null</c>。
    /// </returns>
    public static Matrix? BuildTransform(Visual visual, Visual ancestor)
    {
        if (visual is null || ancestor is null)
        {
            return null;
        }

        // 从 visual 一路往上找到 ancestor 为止。
        var chain = new List<Visual>();
        for (var v = visual; v != null && v != ancestor; v = v.GetVisualParent())
        {
            chain.Add(v);
            if (chain.Count > MaxDepth)
            {
                return null;
            }
        }

        if (chain.Count == 0)
        {
            // visual 就是 ancestor，或者根本不在同一条链上。
            return null;
        }

        // Avalonia 的矩阵乘法是「先应用左边的，再应用右边的」。
        // 所以这里要从最里层往外层依次左乘。
        var m = Matrix.Identity;
        for (var i = 0; i < chain.Count; i++)
        {
            var v = chain[i];
            var local = Matrix.CreateTranslation(v.Bounds.Left, v.Bounds.Top);

            if (v.RenderTransform is ITransform transform)
            {
                var origin = v.RenderTransformOrigin.ToPixels(v.Bounds.Size);
                var toOrigin = Matrix.CreateTranslation(origin.X, origin.Y);
                var fromOrigin = Matrix.CreateTranslation(-origin.X, -origin.Y);
                local = local * (fromOrigin * transform.Value * toOrigin);
            }

            m = m * local;
        }

        return m;
    }
}
