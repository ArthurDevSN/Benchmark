using HardwareBenchmark.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace HardwareBenchmark.UI.Services;

/// <summary>Screens of the application. The first twelve are in the navigation menu.</summary>
public enum PageKey
{
    Dashboard,
    SystemInfo,
    Cpu,
    Gpu,
    Memory,
    Storage,
    Stress,
    Monitoring,
    History,
    Comparison,
    Settings,
    About,

    /// <summary>Details of one run (opened from the dashboard, a benchmark screen or the history).</summary>
    RunDetail,
}

/// <summary>
/// Switches the page shown by the shell. Page view models are singletons, so a page keeps its state (options,
/// results, scroll-independent data) when the user navigates away and back.
/// </summary>
public sealed class NavigationService(IServiceProvider services)
{
    private readonly Stack<(PageKey Key, object? Parameter)> _back = new();

    public event EventHandler? Navigated;

    public PageKey Current { get; private set; } = PageKey.Dashboard;

    public PageViewModel? CurrentPage { get; private set; }

    public bool CanGoBack => _back.Count > 0;

    public static bool IsMenuPage(PageKey key) => key != PageKey.RunDetail;

    /// <summary>Menu pages reset the back stack; other pages (run details) can go back to the page that opened them.</summary>
    public void Navigate(PageKey key, object? parameter = null)
    {
        if (IsMenuPage(key))
        {
            _back.Clear();
        }
        else if (CurrentPage is not null)
        {
            _back.Push((Current, null));
        }

        Show(key, parameter);
    }

    public void GoBack()
    {
        if (_back.TryPop(out var previous))
        {
            Show(previous.Key, previous.Parameter);
        }
        else
        {
            Show(PageKey.Dashboard, null);
        }
    }

    public PageViewModel Resolve(PageKey key) => (PageViewModel)services.GetRequiredService(TypeOf(key));

    private void Show(PageKey key, object? parameter)
    {
        var next = Resolve(key);
        if (!ReferenceEquals(next, CurrentPage))
        {
            CurrentPage?.OnNavigatedFrom();
        }

        Current = key;
        CurrentPage = next;
        next.OnNavigatedTo(parameter);
        Navigated?.Invoke(this, EventArgs.Empty);
    }

    private static Type TypeOf(PageKey key) => key switch
    {
        PageKey.Dashboard => typeof(DashboardViewModel),
        PageKey.SystemInfo => typeof(SystemInfoViewModel),
        PageKey.Cpu => typeof(CpuPageViewModel),
        PageKey.Gpu => typeof(GpuPageViewModel),
        PageKey.Memory => typeof(MemoryPageViewModel),
        PageKey.Storage => typeof(StoragePageViewModel),
        PageKey.Stress => typeof(StressViewModel),
        PageKey.Monitoring => typeof(MonitoringViewModel),
        PageKey.History => typeof(HistoryViewModel),
        PageKey.Comparison => typeof(ComparisonViewModel),
        PageKey.Settings => typeof(SettingsViewModel),
        PageKey.About => typeof(AboutViewModel),
        PageKey.RunDetail => typeof(RunDetailViewModel),
        _ => throw new ArgumentOutOfRangeException(nameof(key), key, null),
    };
}
