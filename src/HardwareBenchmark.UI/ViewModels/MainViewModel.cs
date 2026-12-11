using System.ComponentModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HardwareBenchmark.UI.Localization;
using HardwareBenchmark.UI.Services;
using HardwareBenchmark.UI.Styles;

namespace HardwareBenchmark.UI.ViewModels;

/// <summary>Entry of the navigation menu.</summary>
public sealed class NavItemViewModel : ObservableObject
{
    public NavItemViewModel(PageKey key, Geometry icon)
    {
        Key = key;
        Icon = icon;
        Tr.Instance.LanguageChanged += (_, _) => OnPropertyChanged(nameof(Title));
    }

    public PageKey Key { get; }

    public Geometry Icon { get; }

    public string Title => Tr.T($"nav.{Key}");
}

/// <summary>
/// Shell: navigation menu (side pane on wide windows, overlay on phones), the current page, the status bar of a
/// running benchmark or stress test, and the dialog overlay.
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    /// <summary>Below this width (device-independent pixels) the menu becomes an overlay.</summary>
    public const double NarrowWidth = 760;

    /// <summary>Below this width the menu shows icons only.</summary>
    public const double MediumWidth = 1100;

    private readonly NavigationService _navigation;
    private bool _syncingSelection;

    public MainViewModel(NavigationService navigation, BenchmarkSession session, StressViewModel stress, DialogService dialogs)
    {
        _navigation = navigation;
        Session = session;
        Stress = stress;
        Dialogs = dialogs;
        NavItems =
        [
            new(PageKey.Dashboard, Icons.Dashboard),
            new(PageKey.SystemInfo, Icons.System),
            new(PageKey.Cpu, Icons.Cpu),
            new(PageKey.Gpu, Icons.Gpu),
            new(PageKey.Memory, Icons.Memory),
            new(PageKey.Storage, Icons.Storage),
            new(PageKey.Stress, Icons.Stress),
            new(PageKey.Monitoring, Icons.Monitoring),
            new(PageKey.History, Icons.History),
            new(PageKey.Comparison, Icons.Comparison),
            new(PageKey.Settings, Icons.Settings),
            new(PageKey.About, Icons.About),
        ];
        navigation.Navigated += (_, _) => OnNavigated();
        session.PropertyChanged += OnActivityChanged;
        stress.PropertyChanged += OnActivityChanged;
        Tr.Instance.LanguageChanged += (_, _) => OnPropertyChanged(nameof(PageTitle));
    }

    public IReadOnlyList<NavItemViewModel> NavItems { get; }

    public BenchmarkSession Session { get; }

    public StressViewModel Stress { get; }

    public DialogService Dialogs { get; }

    [ObservableProperty]
    public partial PageViewModel? CurrentPage { get; private set; }

    [ObservableProperty]
    public partial NavItemViewModel? SelectedNavItem { get; set; }

    [ObservableProperty]
    public partial bool IsPaneOpen { get; set; } = true;

    /// <summary>Phone-sized layout: the menu is an overlay opened from the header button.</summary>
    [ObservableProperty]
    public partial bool IsNarrow { get; private set; }

    /// <summary>Tablet-sized layout: the menu shows icons only unless opened.</summary>
    [ObservableProperty]
    public partial bool IsMedium { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(GoBackCommand))]
    public partial bool CanGoBack { get; private set; }

    public string PageTitle => Tr.T($"nav.{_navigation.Current}");

    /// <summary>True while a benchmark or a stress test runs: the status bar is shown on every page.</summary>
    public bool IsActivityVisible => Session.IsRunning || Stress.IsRunning;

    public void Start() => _navigation.Navigate(PageKey.Dashboard);

    /// <summary>Called by the view when its width changes.</summary>
    public void UpdateLayout(double width)
    {
        var narrow = width < NarrowWidth;
        var medium = !narrow && width < MediumWidth;
        if (narrow == IsNarrow && medium == IsMedium && CurrentPage is not null)
        {
            return;
        }

        IsNarrow = narrow;
        IsMedium = medium;
        IsPaneOpen = !narrow && !medium;
    }

    [RelayCommand]
    private void ToggleMenu() => IsPaneOpen = !IsPaneOpen;

    [RelayCommand]
    private void Navigate(PageKey key) => _navigation.Navigate(key);

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void GoBack() => _navigation.GoBack();

    /// <summary>Shows the page of the running activity (benchmark category or stress test).</summary>
    [RelayCommand]
    private void ShowActivity()
    {
        if (Stress.IsRunning)
        {
            _navigation.Navigate(PageKey.Stress);
        }
        else if (Session.CurrentCategory is { } category)
        {
            _navigation.Navigate(category switch
            {
                Domain.Benchmarks.BenchmarkCategory.Cpu => PageKey.Cpu,
                Domain.Benchmarks.BenchmarkCategory.Gpu => PageKey.Gpu,
                Domain.Benchmarks.BenchmarkCategory.Memory => PageKey.Memory,
                _ => PageKey.Storage,
            });
        }
        else
        {
            _navigation.Navigate(PageKey.Dashboard);
        }
    }

    partial void OnSelectedNavItemChanged(NavItemViewModel? value)
    {
        if (_syncingSelection || value is null)
        {
            return;
        }

        _navigation.Navigate(value.Key);
        if (IsNarrow || IsMedium)
        {
            IsPaneOpen = false;
        }
    }

    private void OnNavigated()
    {
        CurrentPage = _navigation.CurrentPage;
        CanGoBack = _navigation.CanGoBack;
        OnPropertyChanged(nameof(PageTitle));
        _syncingSelection = true;
        try
        {
            SelectedNavItem = NavItems.FirstOrDefault(n => n.Key == _navigation.Current);
        }
        finally
        {
            _syncingSelection = false;
        }
    }

    private void OnActivityChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(BenchmarkSession.IsRunning) or nameof(StressViewModel.IsRunning))
        {
            OnPropertyChanged(nameof(IsActivityVisible));
        }
    }
}
