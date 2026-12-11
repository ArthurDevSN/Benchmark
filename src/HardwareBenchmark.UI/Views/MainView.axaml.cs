using Avalonia.Controls;
using HardwareBenchmark.UI.ViewModels;

namespace HardwareBenchmark.UI.Views;

/// <summary>Shell. The menu is a side pane on wide windows, icons only on medium ones and an overlay on phones.</summary>
public partial class MainView : UserControl
{
    public MainView()
    {
        InitializeComponent();
        SizeChanged += (_, e) => UpdateLayout(e.NewSize.Width);
        DataContextChanged += (_, _) => UpdateLayout(Bounds.Width);
    }

    private void UpdateLayout(double width)
    {
        if (DataContext is not MainViewModel vm || width <= 0)
        {
            return;
        }

        vm.UpdateLayout(width);
        Split.DisplayMode = vm.IsNarrow ? SplitViewDisplayMode.Overlay : vm.IsMedium ? SplitViewDisplayMode.CompactOverlay : SplitViewDisplayMode.Inline;
        Split.UseLightDismissOverlayMode = vm.IsNarrow || vm.IsMedium;
    }
}
