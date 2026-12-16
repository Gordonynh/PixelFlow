namespace ClassIsland.UltraCodeShared;

/// <summary>
/// 提醒文字的取色方式。
/// </summary>
public enum UltraCodeTextColorMode
{
    /// <summary>
    /// 自适应：压在强调色上的笔画取近黑，压在暗背景上的笔画取近白，
    /// 两者在色带边界处硬切。
    /// </summary>
    Auto = 0,

    /// <summary>自定义：整条文字用同一个用户挑的颜色。</summary>
    Custom = 1,

    /// <summary>纯色：按强调色亮度自动选一支单色，整条文字统一用它。</summary>
    Solid = 2
}
