using System;

namespace PCL.Core.App;

/// <summary>
/// 侧边栏的尺寸与两档独立宽度范围（DIP）。展开模式沿用原始字体令牌；
/// 收起模式的图标、指示格与头像会随 32–64px 栏宽同步连续缩放，其中图标与指示格尺寸由两种模式共用。
/// </summary>
public static class SidebarLayoutMetrics
{
    /// <summary>展开栏默认宽度。</summary>
    public const double ExpandedDefaultWidth = 200d;

    /// <summary>展开栏最小宽度。</summary>
    public const double ExpandedMinWidth = 180d;

    /// <summary>展开栏最大宽度。</summary>
    public const double ExpandedMaxWidth = 260d;

    /// <summary>收起栏默认宽度，同时也是最小允许宽度。</summary>
    public const double CollapsedDefaultWidth = 56d;

    /// <summary>收起栏最小宽度；不能再继续缩窄。</summary>
    public const double CollapsedMinWidth = 32d;

    /// <summary>收起栏最大宽度。</summary>
    public const double CollapsedMaxWidth = 64d;

    /// <summary>导航项选中/Hover/Pressed 指示背景的统一边长，也是图标居中所在的逻辑格。</summary>
    public const double IndicatorSize = 48d;

    /// <summary>收起模式指示格的最小边长，对应 32px 栏宽；指示格尺寸同样由两种模式共用。</summary>
    public const double CollapsedMinIndicatorSize = 24d;

    /// <summary>收起栏的导航图标最大边长，对应 64px 栏宽；也是两种模式共用的图标尺寸上限。</summary>
    public const double CollapsedMaxNavIconSize = 26d;

    /// <summary>收起模式导航图标的最小边长，对应 32px 栏宽。</summary>
    public const double CollapsedMinNavIconSize = 13d;

    /// <summary>所有导航项统一的行高/点击高度。</summary>
    public const double NavItemHeight = 52d;

    /// <summary>展开模式顶部头像的固定尺寸。</summary>
    public const double ExpandedAvatarSize = 36d;

    /// <summary>收起模式顶部头像的最小尺寸，对应 32px 栏宽。</summary>
    public const double CollapsedMinAvatarSize = 24d;

    /// <summary>收起模式顶部头像的最大尺寸，对应 64px 栏宽。</summary>
    public const double CollapsedMaxAvatarSize = 48d;

    /// <summary>按收起栏当前宽度计算头像尺寸，使其随宽度连续缩放。</summary>
    public static double GetCollapsedAvatarSize(double sidebarWidth)
    {
        var progress = GetCollapsedProgress(sidebarWidth);
        return CollapsedMinAvatarSize
            + (CollapsedMaxAvatarSize - CollapsedMinAvatarSize) * progress;
    }

    /// <summary>按收起栏当前宽度计算导航图标指示格边长；展开模式复用收起栏的固定结果。</summary>
    public static double GetCollapsedIndicatorSize(double sidebarWidth)
    {
        var progress = GetCollapsedProgress(sidebarWidth);
        return CollapsedMinIndicatorSize
            + (IndicatorSize - CollapsedMinIndicatorSize) * progress;
    }

    /// <summary>按收起栏当前宽度计算导航图标边长；展开模式复用收起栏的固定结果。</summary>
    public static double GetCollapsedNavIconSize(double sidebarWidth)
    {
        var progress = GetCollapsedProgress(sidebarWidth);
        return CollapsedMinNavIconSize
            + (CollapsedMaxNavIconSize - CollapsedMinNavIconSize) * progress;
    }

    private static double GetCollapsedProgress(double sidebarWidth)
    {
        return Math.Clamp(
            (sidebarWidth - CollapsedMinWidth) / (CollapsedMaxWidth - CollapsedMinWidth),
            0d,
            1d);
    }
}
