using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HardwareBenchmark.Application.Benchmarking;
using HardwareBenchmark.Application.Comparison;
using HardwareBenchmark.Application.Settings;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.Engine.Abstractions;
using HardwareBenchmark.UI.Formatting;
using HardwareBenchmark.UI.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace HardwareBenchmark.UI.Services;

/// <summary>
/// The benchmark run of the application (one at a time). Measurements run on worker threads; progress reaches the UI
/// thread coalesced (at most one pending update), so the interface stays responsive whatever the report rate.
/// </summary>
public sealed partial class BenchmarkSession : ObservableObject
{
    private readonly BenchmarkOrchestrator _orchestrator;
    private readonly ExecutionGate _gate;
    private readonly HistoryService _history;
    private readonly SettingsService _settings;
    private readonly ILogger _logger;
    private readonly ConcurrentQueue<TestResult> _completed = new();
    private readonly DispatcherTimer _clock;
    private readonly Stopwatch _stopwatch = new();
    private BenchmarkProgress? _latest;
    private int _posted;
    private TimeSpan? _remaining;
    private long _remainingAt;
    private CancellationTokenSource? _cancellation;

    public BenchmarkSession(BenchmarkOrchestrator orchestrator, ExecutionGate gate, HistoryService history, SettingsService settings, ILogger<BenchmarkSession>? logger = null)
    {
        _orchestrator = orchestrator;
        _gate = gate;
        _history = history;
        _settings = settings;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
        _clock = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => UpdateClock());
        Tr.Instance.LanguageChanged += (_, _) => Apply();
    }

    public event EventHandler<BenchmarkRun>? RunFinished;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    public partial bool IsRunning { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    public partial bool IsCancelling { get; private set; }

    /// <summary>Categories of the run in progress (or of the last run).</summary>
    [ObservableProperty]
    public partial IReadOnlyList<BenchmarkCategory> ActiveCategories { get; private set; } = [];

    [ObservableProperty]
    public partial string CurrentTest { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial BenchmarkCategory? CurrentCategory { get; private set; }

    [ObservableProperty]
    public partial string StepText { get; private set; } = string.Empty;

    /// <summary>0..100.</summary>
    [ObservableProperty]
    public partial double OverallPercent { get; private set; }

    [ObservableProperty]
    public partial string OverallPercentText { get; private set; } = string.Empty;

    /// <summary>0..100 of the current test.</summary>
    [ObservableProperty]
    public partial double TestPercent { get; private set; }

    [ObservableProperty]
    public partial string ElapsedText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string RemainingText { get; private set; } = string.Empty;

    /// <summary>Results of the tests finished so far in the current run.</summary>
    public ObservableCollection<TestResult> CompletedTests { get; } = [];

    [ObservableProperty]
    public partial BenchmarkRun? LastRun { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<PerformanceChange> LastChanges { get; private set; } = [];

    /// <summary>Error of the last attempt (could not start, failed, could not be saved).</summary>
    [ObservableProperty]
    public partial string? LastError { get; private set; }

    /// <summary>Information about the last attempt (cancelled and not stored...).</summary>
    [ObservableProperty]
    public partial string? LastNotice { get; private set; }

    /// <summary>True while a benchmark or a stress test is measuring.</summary>
    public bool IsMeasuring => IsRunning || _gate.IsBusy;

    public IReadOnlyList<BenchmarkCategory> AvailableCategories => _orchestrator.AvailableCategories;

    public bool IsScoringCalibrated => _orchestrator.Scoring.References.IsCalibrated;

    public string ScoringModelVersion => _orchestrator.Scoring.Version;

    /// <summary>Request with the user's settings (storage target, GPU preset, thread pinning, telemetry...).</summary>
    public BenchmarkRequest CreateRequest(IReadOnlyCollection<BenchmarkCategory> categories, BenchmarkMode mode, int? threads = null) =>
        CreateRequest(_settings.Current, categories, mode, threads);

    public static BenchmarkRequest CreateRequest(AppSettings settings, IReadOnlyCollection<BenchmarkCategory> categories, BenchmarkMode mode, int? threads = null) => new()
    {
        Categories = categories,
        Mode = mode,
        Threads = threads,
        PinThreads = settings.PinThreads,
        CollectTelemetry = settings.CollectTelemetry,
        Storage = new StorageTestOptions
        {
            TargetDirectory = string.IsNullOrWhiteSpace(settings.StorageTargetDirectory) ? null : settings.StorageTargetDirectory,
            FileSizeBytes = settings.StorageFileSizeMiB is { } mib ? mib * 1024L * 1024 : null,
            UseDirectIo = settings.StorageDirectIo,
        },
        Gpu = new GpuTestOptions
        {
            Preset = settings.GpuPreset,
            Resolution = settings.GpuResolution,
            PreferredApi = settings.GpuApi,
            AllowSoftwareRenderer = settings.GpuAllowSoftwareRenderer,
        },
    };

    /// <summary>Lists the tests of a request with their availability (runs on the thread pool: plans can probe hardware).</summary>
    public Task<IReadOnlyList<(TestDefinition Definition, TestAvailability Availability)>> DescribePlanAsync(BenchmarkRequest request) =>
        Task.Run(() => _orchestrator.DescribePlan(request));

    /// <summary>
    /// Runs the request, stores the result in the history (unless cancelled) and looks for changes against earlier
    /// runs of this device. Returns null when the run could not start.
    /// </summary>
    public async Task<BenchmarkRun?> RunAsync(BenchmarkRequest request)
    {
        if (IsRunning)
        {
            return null;
        }

        LastError = null;
        LastNotice = null;
        if (_gate.IsBusy)
        {
            LastError = Tr.T("run.busy");
            return null;
        }

        ActiveCategories = [.. request.Categories];
        CompletedTests.Clear();
        _completed.Clear();
        _latest = null;
        _remaining = null;
        LastChanges = [];
        CurrentTest = Tr.T("run.phase.Preparing");
        CurrentCategory = null;
        StepText = string.Empty;
        OverallPercent = 0;
        TestPercent = 0;
        OverallPercentText = Fmt.Percent(0);
        RemainingText = string.Empty;
        IsRunning = true;
        _stopwatch.Restart();
        _clock.Start();
        UpdateClock();
        _cancellation = new CancellationTokenSource();

        BenchmarkRun? run = null;
        try
        {
            run = await _orchestrator.RunAsync(request, new SessionProgress(this), _cancellation.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            LastNotice = Tr.T("run.cancelledEarly");
        }
        catch (InvalidOperationException ex) when (_gate.IsBusy)
        {
            _logger.LogWarning(ex, "Benchmark not started");
            LastError = Tr.T("run.busy");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Benchmark failed");
            LastError = Tr.F("run.failed", ex.Message);
        }
        finally
        {
            _clock.Stop();
            _stopwatch.Stop();
            _cancellation.Dispose();
            _cancellation = null;
            Apply();
            IsRunning = false;
            IsCancelling = false;
            RemainingText = string.Empty;
        }

        if (run is null)
        {
            return null;
        }

        LastRun = run;
        if (run.Status == RunStatus.Cancelled)
        {
            LastNotice = Tr.T("run.cancelledNotSaved");
        }
        else
        {
            try
            {
                await _history.SaveAsync(run).ConfigureAwait(true);
                if (_settings.Current.DetectRegressions)
                {
                    LastChanges = await _history.DetectChangesAsync(run).ConfigureAwait(true);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "The run could not be stored");
                LastError = Tr.F("run.saveFailed", ex.Message);
            }
        }

        RunFinished?.Invoke(this, run);
        return run;
    }

    [RelayCommand(CanExecute = nameof(CanCancel))]
    public void Cancel()
    {
        if (_cancellation is { IsCancellationRequested: false } cancellation)
        {
            IsCancelling = true;
            cancellation.Cancel();
        }
    }

    public void ClearMessages()
    {
        LastError = null;
        LastNotice = null;
    }

    private bool CanCancel() => IsRunning && !IsCancelling;

    private void OnReport(BenchmarkProgress value)
    {
        if (value.CompletedTest is { } test)
        {
            _completed.Enqueue(test);
        }

        Volatile.Write(ref _latest, value);
        if (Interlocked.Exchange(ref _posted, 1) == 0)
        {
            Dispatcher.UIThread.Post(Apply, DispatcherPriority.Background);
        }
    }

    private void Apply()
    {
        Volatile.Write(ref _posted, 0);
        while (_completed.TryDequeue(out var test))
        {
            CompletedTests.Add(test);
        }

        var progress = Volatile.Read(ref _latest);
        if (progress is null)
        {
            return;
        }

        CurrentCategory = progress.CurrentCategory;
        CurrentTest = progress.Phase == BenchmarkPhase.Running && progress.CurrentTestId is { } id
            ? Tr.Instance.Localizer.TestName(id, progress.CurrentTestName ?? id)
            : Tr.T($"run.phase.{progress.Phase}");
        StepText = progress.TestCount > 0 && progress.TestIndex > 0 ? Tr.F("run.step", progress.TestIndex, progress.TestCount) : string.Empty;
        OverallPercent = Math.Clamp(progress.OverallFraction * 100, 0, 100);
        OverallPercentText = Fmt.Percent(progress.OverallFraction);
        TestPercent = Math.Clamp(progress.TestFraction * 100, 0, 100);
        if (progress.EstimatedRemaining != _remaining || _remaining is null)
        {
            _remaining = progress.EstimatedRemaining;
            _remainingAt = Stopwatch.GetTimestamp();
        }

        UpdateClock();
    }

    private void UpdateClock()
    {
        ElapsedText = Fmt.Duration(_stopwatch.Elapsed);
        if (IsRunning && _remaining is { } remaining)
        {
            var left = remaining - Stopwatch.GetElapsedTime(_remainingAt);
            RemainingText = Fmt.Duration(left > TimeSpan.Zero ? left : TimeSpan.Zero);
        }
        else
        {
            // No estimate yet (the first tests are still being timed): show a dash rather than a made-up figure.
            RemainingText = IsRunning ? "—" : string.Empty;
        }
    }

    private sealed class SessionProgress(BenchmarkSession owner) : IProgress<BenchmarkProgress>
    {
        public void Report(BenchmarkProgress value) => owner.OnReport(value);
    }
}
