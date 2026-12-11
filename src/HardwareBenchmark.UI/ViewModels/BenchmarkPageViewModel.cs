using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Application.Benchmarking;
using HardwareBenchmark.Application.Settings;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.UI.Localization;
using HardwareBenchmark.UI.Services;

namespace HardwareBenchmark.UI.ViewModels;

/// <summary>
/// Screen of one benchmark category: the test plan with the availability of each test on this device, the options,
/// the run with live results, and the latest results of the category.
/// </summary>
public abstract partial class BenchmarkPageViewModel : PageViewModel
{
    private readonly HistoryService _history;
    private readonly NavigationService _navigation;
    private bool _loaded;
    private int _planVersion;

    protected BenchmarkPageViewModel(BenchmarkCategory category, BenchmarkSession session, HistoryService history, NavigationService navigation, SettingsService settings)
    {
        Category = category;
        Session = session;
        Settings = settings;
        _history = history;
        _navigation = navigation;
        Modes = [.. Enum.GetValues<BenchmarkMode>().Select(m => Choice<BenchmarkMode>.Key(m, $"mode.{m}"))];
        SelectedMode = Modes.Find(settings.Current.DefaultMode);
        session.PropertyChanged += OnSessionChanged;
        session.CompletedTests.CollectionChanged += OnCompletedTests;
        session.RunFinished += OnRunFinished;
        settings.Changed += (_, _) => OnSettingsChanged();
        history.Changed += async (_, _) =>
        {
            if (_loaded && !Session.IsRunning)
            {
                await LoadLatestAsync();
            }
        };
        Tr.Instance.LanguageChanged += async (_, _) =>
        {
            OnPropertyChanged(nameof(Title));
            OnPropertyChanged(nameof(Description));
            if (_loaded)
            {
                await LoadPlanAsync();
                if (Results?.Run is { } run)
                {
                    Results = new RunResultsViewModel(run, Session.IsScoringCalibrated, [Category]);
                }
            }
        };
    }

    public BenchmarkCategory Category { get; }

    public BenchmarkSession Session { get; }

    protected SettingsService Settings { get; }

    public string Title => Tr.Instance.Localizer.Category(Category);

    public string Description => Tr.T($"page.{Category}.description");

    public IReadOnlyList<Choice<BenchmarkMode>> Modes { get; }

    [ObservableProperty]
    public partial Choice<BenchmarkMode>? SelectedMode { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<PlanItem> Plan { get; private set; } = [];

    [ObservableProperty]
    public partial string PlanSummary { get; private set; } = string.Empty;

    /// <summary>Reason shared by several unavailable tests (no GPU driver, missing permission), shown once above the list.</summary>
    [ObservableProperty]
    public partial string? PlanNote { get; private set; }

    [ObservableProperty]
    public partial bool IsPlanLoading { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunCommand))]
    public partial bool HasRunnableTests { get; private set; }

    /// <summary>Results of this category's tests finished during the current run.</summary>
    public ObservableCollection<TestRowViewModel> LiveResults { get; } = [];

    [ObservableProperty]
    public partial RunResultsViewModel? Results { get; private set; }

    public bool HasResults => Results is not null;

    [ObservableProperty]
    public partial string? Error { get; private set; }

    /// <summary>This category is being measured now.</summary>
    public bool IsRunningHere => Session.IsRunning && Session.ActiveCategories.Contains(Category);

    /// <summary>Another measurement (other categories or a stress test) is running.</summary>
    public bool IsBusyElsewhere => Session.IsMeasuring && !IsRunningHere;

    /// <summary>Worker threads of multi-threaded tests (null = all logical processors).</summary>
    protected virtual int? Threads => null;

    public override async void OnNavigatedTo(object? parameter)
    {
        OnPropertyChanged(nameof(IsBusyElsewhere));
        RunCommand.NotifyCanExecuteChanged();
        if (_loaded)
        {
            return;
        }

        _loaded = true;
        await Task.WhenAll(LoadPlanAsync(), LoadLatestAsync());
    }

    /// <summary>Rebuilds the plan after an option changed (GPU API, storage folder...).</summary>
    protected async void ReloadPlan()
    {
        if (_loaded)
        {
            await LoadPlanAsync();
        }
    }

    protected BenchmarkRequest CreateRequest() =>
        Session.CreateRequest([Category], SelectedMode?.Value ?? BenchmarkMode.Standard, Threads);

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task RunAsync()
    {
        LiveResults.Clear();
        Error = null;
        await Session.RunAsync(CreateRequest());
    }

    private bool CanRun() => !Session.IsMeasuring && HasRunnableTests;

    [RelayCommand]
    private void OpenResults()
    {
        if (Results?.Run is { } run && run.Status != RunStatus.Cancelled)
        {
            _navigation.Navigate(PageKey.RunDetail, run.Id);
        }
    }

    [RelayCommand]
    private async Task RefreshPlanAsync() => await LoadPlanAsync();

    partial void OnResultsChanged(RunResultsViewModel? value) => OnPropertyChanged(nameof(HasResults));

    partial void OnSelectedModeChanged(Choice<BenchmarkMode>? value) => ReloadPlan();

    private async Task LoadPlanAsync()
    {
        var version = ++_planVersion;
        IsPlanLoading = true;
        try
        {
            var plan = await Session.DescribePlanAsync(CreateRequest());
            if (version != _planVersion)
            {
                return;
            }

            var l = Tr.Instance.Localizer;
            var items = plan.Select(p => new PlanItem(
                l.TestName(p.Definition.Id, p.Definition.Name),
                p.Definition.Description,
                Details(p.Definition),
                p.Availability.IsSupported,
                p.Availability.Reason)).ToList();
            var shared = items.Where(p => !p.IsSupported && p.HasReason).GroupBy(p => p.Reason).Where(g => g.Count() >= 2).MaxBy(g => g.Count())?.Key;
            PlanNote = shared;
            Plan = shared is null ? items : [.. items.Select(p => p.Reason == shared ? p with { Reason = null } : p)];
            var supported = Plan.Count(p => p.IsSupported);
            PlanSummary = Tr.F("plan.summary", Plan.Count, supported, Plan.Count - supported);
            HasRunnableTests = supported > 0;
            Error = null;
        }
        catch (Exception ex)
        {
            Error = Tr.F("error.plan", ex.Message);
            HasRunnableTests = false;
        }
        finally
        {
            if (version == _planVersion)
            {
                IsPlanLoading = false;
            }
        }
    }

    private static string Details(TestDefinition d)
    {
        var l = Tr.Instance.Localizer;
        var parts = new List<string>();

        // One core or all cores matters for processor and memory tests; GPU and storage tests are not threaded that way.
        if (d.Category is BenchmarkCategory.Cpu or BenchmarkCategory.Memory)
        {
            parts.Add(l[$"threading.{d.Threading}"]);
        }

        parts.Add(d.Unit);
        if (d.Category == BenchmarkCategory.Cpu)
        {
            parts.Add(d.Class == WorkloadClass.Accelerated && d.Variant is { } variant ? $"{l[$"class.{d.Class}"]} ({variant})" : l[$"class.{d.Class}"]);
        }
        if (d.ScoreKind is null)
        {
            parts.Add(Tr.T("plan.informational"));
        }

        return string.Join(" · ", parts);
    }

    private async Task LoadLatestAsync()
    {
        try
        {
            var latest = (await _history.QueryAsync(new RunQuery { Kind = RunKind.Benchmark, Category = Category, Take = 1 })).FirstOrDefault();
            if (latest is not null && await _history.GetAsync(latest.Id) is { } run)
            {
                Results = new RunResultsViewModel(run, Session.IsScoringCalibrated, [Category]);
            }
        }
        catch (Exception ex)
        {
            Error = Tr.F("error.history", ex.Message);
        }
    }

    private void OnCompletedTests(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            LiveResults.Clear();
            return;
        }

        foreach (var test in e.NewItems?.OfType<TestResult>() ?? [])
        {
            if (test.Category == Category)
            {
                LiveResults.Add(new TestRowViewModel(test));
            }
        }
    }

    private void OnRunFinished(object? sender, BenchmarkRun run)
    {
        if (run.Categories.Contains(Category))
        {
            Results = new RunResultsViewModel(run, Session.IsScoringCalibrated, [Category]);
        }
    }

    private void OnSessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(BenchmarkSession.IsRunning) or nameof(BenchmarkSession.ActiveCategories))
        {
            OnPropertyChanged(nameof(IsRunningHere));
            OnPropertyChanged(nameof(IsBusyElsewhere));
            RunCommand.NotifyCanExecuteChanged();
        }
    }

    /// <summary>Called after any preference changed (on this page or elsewhere): refresh the option properties.</summary>
    protected virtual void OnSettingsChanged()
    {
    }

    /// <summary>Applies a change to the settings (options of the screen are stored as preferences).</summary>
    protected void Update(Func<AppSettings, AppSettings> change) => Settings.Update(change);
}
