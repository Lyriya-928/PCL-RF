using Avalonia.Controls;
using PCL.Navigation;

namespace PCL.Views.Pages.Launch;

/// <summary>
/// 启动页宿主：把原启动控件嵌入主页右侧的单一内容区，避免再占用固定宽度的左栏；
/// 两个页面实例仍由宿主缓存，主入口往返切换时不重建页面状态。
/// </summary>
public sealed class PageLaunchHost : IPageHost
{
    private readonly PageLaunchRight _right;

    public PageLaunchHost(PageLaunchLeft left, PageLaunchRight right)
    {
        _right = right;
        right.AttachHero(left);
    }

    public PageId Page => PageIds.Launch;

    public MainTab? Tab => MainTab.Launch;

    public double LeftWidth => 0d;

    public string GetTitle(PageRoute stack)
    {
        return string.Empty;
    }

    public Control? GetLeft(PageRoute stack) => null;

    public Control GetRight(PageRoute stack)
    {
        return _right;
    }
}
