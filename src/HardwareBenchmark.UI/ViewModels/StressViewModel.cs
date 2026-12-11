using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Avalonia.Threading;
using HardwareBenchmark.Application.Benchmarking;
using HardwareBenchmark.Application.Stress;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Hardware;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.Engine.Abstractions;
using HardwareBenchmark.UI.Controls;
using HardwareBenchmark.UI.Formatting;
using HardwareBenchmark.UI.Localization;
using HardwareBenchmark.UI.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace HardwareBenchmark.UI.ViewModels;

/// <summary>
/// Stress test: options checked by the safety policy before anything starts, confirmation of long tests, live
/// throughput, temperatures and errors, immediate stop (button, focus loss, background) and the verdict.
/// </summary>
public sealed partial class StressViewModel : PageViewModel
{
    private const int MaxLivePoints = 7200;
    private readonly StressTestService _service;
    private readonly ExecutionGate _gate;
    private readonly HistoryService _history;
    private readonly SettingsService _settings;
    private readonly DialogService _dialogs;
    private readonly NavigationService _navigation;
    private readonly ILogger _logger;
    private readonly List<double> _times = [];
    private readonly List<List<double>> _throughput = [];
    private readonly List<double> _cpuTemperature = [];
    private readonly List<double> _gpuTemperature = [];
    private readonly List<double> _frequency = [];
    private IReadOnlyList<string> _workloadNames = [];
    private IReadOnlyList<string> _workloadUnits = [];
    private StressTestSession? _session;
    private StressProgress? _latest;
    private int _posted;
    private int _evaluation;
    private StressPreflight? _preflight;
    private Guid? _resultId;
    private bool _visited;

    public StressViewModel(
        StressTestService service,
        ExecutionGate gate,
        HistoryService history,
        SettingsService settings,
        DialogService dialogs,
        NavigationService navigation,
        AppActivityService activity,
        ILogger<StressViewModel>? logger = null)
    {
        _service = service;
        _gate = gate;
        _history = history;
        _settings = settings;
        _dialogs = dialogs;
        _navigation = navigation;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
        Kinds = [.. Enum.GetValues<StressTestKind>().Select(k => Choice<StressTestKind>.Key(k, $"stressKind.{k}"))];
        SelectedKind = Kinds[0];
        Durations = [.. StressTestRequest.StandardDurations.Select(d => new Choice<TimeSpan?>(d, () => Fmt.Minutes(d))), Choice<TimeSpan?>.Key(null, "stress.custom")];
        SelectedDuration = Durations[1];
        activity.Deactivated += OnDeactivated;
        settings.Changed += (_, _) =>
        {
            OnPropertyChanged(nameof(MaxCpuTemperature));
            OnPropertyChanged(nameof(MaxGpuTemperature));
        };
        Tr.Instance.LanguageChanged += (_, _) =>
        {
            ShowPreflight();
            ShowLive();
            if (_lastRun is { } run)
            {
                Result = new RunResultsViewModel(run, false);
            }
        };
    }

    private BenchmarkRun? _lastRun;

    public IReadOnlyList<Choice<StressTestKind>> Kinds { get; }

    [ObservableProperty]
    public partial Choice<StressTestKind>? SelectedKind { get; set; }

    public IReadOnlyList<Choice<TimeSpan?>> Durations { get; }

    [ObservableProperty]
    public partial Choice<TimeSpan?>? SelectedDuration { get; set; }

    public bool IsCustomDuration => SelectedDuration is { Value: null };

    [ObservableProperty]
    public partial decimal? CustomMinutes { get; set; } = 3;

    public decimal? MaxCpuTemperature
    {
        get => (decimal)_settings.Current.StressMaxCpuTemperatureC;
        set
        {
            if (value is { } v && (double)v != _settings.Current.StressMaxCpuTemperatureC)
            {
                _settings.Update(s => s with { StressMaxCpuTemperatureC = (double)v });
                OnPropertyChanged();
                Evaluate();
            }
        }
    }

    public decimal? MaxGpuTemperature
    {
        get => (decimal)_settings.Current.StressMaxGpuTemperatureC;
        set
        {
            if (value is { } v && (double)v != _settings.Current.StressMaxGpuTemperatureC)
            {
                _settings.Update(s => s with { StressMaxGpuTemperatureC = (double)v });
                OnPropertyChanged();
                Evaluate();
            }
        }
    }

    public decimal MinTemperature => (decimal)StressSafetyPolicy.MinUserTemperatureC;

    public decimal MaxTemperature => (decimal)StressSafetyPolicy.MaxUserTemperatureC;

    [ObservableProperty]
    public partial bool IsEvaluating { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    public partial bool IsAllowed { get; private set; }

    [ObservableProperty]
    public partial string? RejectReason { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<string> Limits { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<string> Warnings { get; private set; } = [];

    public bool HasWarnings => Warnings.Count > 0;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(StopCommand))]
    public partial bool IsRunning { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StopCommand))]
    public partial bool IsStopping { get; private set; }

    [ObservableProperty]
    public partial string StatusText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial double Percent { get; private set; }

    [ObservableProperty]
    public partial string ElapsedText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string RemainingText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<InfoRow> LiveValues { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ChartModel> LiveCharts { get; private set; } = [];

    [ObservableProperty]
    public partial string? LiveMessage { get; private set; }

    [ObservableProperty]
    public partial RunResultsViewModel? Result { get; private set; }

    public bool HasResult => Result is not null;

    [ObservableProperty]
    public partial string? ResultNote { get; private set; }

    [ObservableProperty]
    public partial string? Error { get; private set; }

    public override void OnNavigatedTo(object? parameter)
    {
        _visited = true;
        if (!IsRunning)
        {
            Evaluate();
        }
    }

    partial void OnSelectedKindChanged(Choice<StressTestKind>? value) => Evaluate();

    partial void OnSelectedDurationChanged(Choice<TimeSpan?>? value)
    {
        OnPropertyChanged(nameof(IsCustomDuration));
        Evaluate();
    }

    partial void OnCustomMinutesChanged(decimal? value) => Evaluate();

    partial void OnWarningsChanged(IReadOnlyList<string> value) => OnPropertyChanged(nameof(HasWarnings));

    partial void OnResultChanged(RunResultsViewModel? value) => OnPropertyChanged(nameof(HasResult));

    private TimeSpan Duration => SelectedDuration?.Value ?? TimeSpan.FromMinutes((double)Math.Clamp(CustomMinutes ?? 1, 0.2m, 600m));

    private StressTestRequest CreateRequest(bool confirmed) => new()
    {
        Kind = SelectedKind?.Value ?? StressTestKind.Cpu,
        Duration = Duration,
        LongRunConfirmed = confirmed,
        MaxCpuTemperatureC = _settings.Current.StressMaxCpuTemperatureC,
        MaxGpuTemperatureC = _settings.Current.StressMaxGpuTemperatureC,
        Gpu = new GpuTestOptions
        {
            Preset = _settings.Current.GpuPreset,
            Resolution = _settings.Current.GpuResolution,
            PreferredApi = _settings.Current.GpuApi,
            AllowSoftwareRenderer = _settings.Current.GpuAllowSoftwareRenderer,
        },
        SampleInterval = TimeSpan.FromSeconds(1),
    };

    private async void Evaluate()
    {
        // Nothing is probed before the page is first shown (the preflight discovers sensors and graphics workloads).
        if (IsRunning || !_visited)
        {
            return;
        }

        var version = ++_evaluation;
        IsEvaluating = true;
        try
        {
            // The confirmation is asked when starting; the preview shows the other conditions.
            // Off the UI thread: checking the workloads can initialize a graphics context.
            var request = CreateRequest(confirmed: true);
            var preflight = await Task.Run(() => _service.EvaluateAsync(request));
            if (version == _evaluation)
            {
                _preflight = preflight;
                ShowPreflight();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Stress preflight failed");
            if (version == _evaluation)
            {
                IsAllowed = false;
                RejectReason = ex.Message;
            }
        }
        finally
        {
            if (version == _evaluation)
            {
                IsEvaluating = false;
            }
        }
    }

    private void ShowPreflight()
    {
        if (_preflight is not { } p)
        {
            return;
        }

        var l = Tr.Instance.Localizer;
        IsAllowed = p.Allowed;
        RejectReason = p.Reason is { } reason ? l.Text(reason) : null;
        Warnings = [.. p.Warnings.Select(l.Text)];
        var limits = new List<string> { Tr.F("limit.duration", Fmt.Minutes(p.Limits.MaxDuration)) };
        if (p.Limits.MaxCpuTemperatureC is { } cpu)
        {
            limits.Add(Tr.F("limit.cpuTemp", l.Number(cpu, 0)));
        }

        if (p.Limits.MaxGpuTemperatureC is { } gpu)
        {
            limits.Add(Tr.F("limit.gpuTemp", l.Number(gpu, 0)));
        }

        if (p.Limits.HasOsThermalState)
        {
            limits.Add(Tr.T(p.Limits.StopOnSeriousThermalState ? "limit.osThermalSerious" : "limit.osThermalCritical"));
        }

        limits.Add(Tr.F("limit.battery", l.Number(p.Limits.MinBatteryPercent, 0)));
        limits.Add(Tr.F("limit.memory", l.Number(p.Limits.MinAvailableMemoryPercent, 0)));
        limits.Add(Tr.T("limit.focus"));
        limits.Add(Tr.T("limit.suspend"));
        Limits = limits;
    }

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        Error = null;
        if (_gate.IsBusy)
        {
            Error = Tr.T("run.busy");
            return;
        }

        var duration = Duration;
        var confirmed = false;
        if (_preflight?.RequiresConfirmation(duration) ?? duration >= StressSafetyPolicy.ConfirmationThreshold)
        {
            confirmed = await _dialogs.ConfirmAsync(
                Tr.T("stress.confirmTitle"),
                Tr.F("stress.confirmMessage", Fmt.Minutes(duration), Tr.Instance.Localizer.StressKind(SelectedKind?.Value ?? StressTestKind.Cpu)),
                Tr.T("stress.start"),
                Tr.T("common.cancel"));
            if (!confirmed)
            {
                return;
            }
        }

        ResetLive();
        Result = null;
        ResultNote = null;
        _lastRun = null;
        try
        {
            IsRunning = true;
            StatusText = Tr.T("stress.starting");
            var request = CreateRequest(confirmed);
            var sink = new StressProgressSink(this);
            _session = await Task.Run(() => _service.StartAsync(request, sink));
        }
        catch (StressTestRejectedException ex)
        {
            IsRunning = false;
            Error = ex.Message;
            Evaluate();
            return;
        }
        catch (Exception ex)
        {
            IsRunning = false;
            _logger.LogError(ex, "Stress test could not start");
            Error = Tr.F("run.failed", ex.Message);
            return;
        }

        BenchmarkRun? run = null;
        try
        {
            run = await _session.Completion;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Stress test failed");
            Error = Tr.F("run.failed", ex.Message);
        }
        finally
        {
            ApplyLive();
            _session = null;
            IsRunning = false;
            IsStopping = false;
            RemainingText = string.Empty;
        }

        if (run is not null)
        {
            await FinishAsync(run);
        }

        Evaluate();
    }

    private bool CanStart() => !IsRunning && IsAllowed;

    [RelayCommand(CanExecute = nameof(CanStop))]
    private void Stop()
    {
        IsStopping = true;
        StatusText = Tr.T("stress.stopping");
        _session?.Stop(StressStopReason.UserRequest);
    }

    private bool CanStop() => IsRunning && !IsStopping;

    [RelayCommand]
    private void OpenResult()
    {
        if (_resultId is { } id)
        {
            _navigation.Navigate(PageKey.RunDetail, id);
        }
    }

    private async Task FinishAsync(BenchmarkRun run)
    {
        _lastRun = run;
        Result = new RunResultsViewModel(run, false);
        _resultId = null;
        var verdict = run.Stress?.Verdict ?? StressVerdict.Cancelled;
        if (verdict == StressVerdict.Cancelled)
        {
            ResultNote = Tr.T("stress.cancelledNotSaved");
            return;
        }

        try
        {
            await _history.SaveAsync(run);
            _resultId = run.Id;
            ResultNote = Tr.T("stress.saved");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Stress result could not be stored");
            Error = Tr.F("run.saveFailed", ex.Message);
        }
    }

    private void OnDeactivated(object? sender, AppDeactivation reason)
    {
        if (_session is { } session && IsRunning)
        {
            _logger.LogWarning("Stress test stopped: application inactive ({Reason})", reason);
            session.Stop(StressStopReason.ApplicationInactive, reason switch
            {
                AppDeactivation.FocusLost => "The application window lost the focus.",
                AppDeactivation.Minimized => "The application window was minimized.",
                _ => "The application went to the background or the system is suspending.",
            });
            IsStopping = true;
            StatusText = Tr.T("stress.stoppedInactive");
        }
    }

    private void ResetLive()
    {
        _times.Clear();
        _throughput.Clear();
        _cpuTemperature.Clear();
        _gpuTemperature.Clear();
        _frequency.Clear();
        _workloadNames = [];
        _workloadUnits = [];
        _latest = null;
        Percent = 0;
        ElapsedText = Fmt.Duration(TimeSpan.Zero);
        RemainingText = Fmt.Duration(Duration);
        LiveValues = [];
        LiveCharts = [];
        LiveMessage = null;
    }

    private void OnProgress(StressProgress progress)
    {
        Volatile.Write(ref _latest, progress);
        lock (_times)
        {
            if (_times.Count >= MaxLivePoints)
            {
                return;
            }

            if (_workloadNames.Count == 0)
            {
                _workloadNames = progress.Workloads.Select(w => w.Name).ToList();
                _workloadUnits = progress.Workloads.Select(w => w.Unit).ToList();
                foreach (var _ in progress.Workloads)
                {
                    _throughput.Add([]);
                }
            }

            _times.Add(progress.Elapsed.TotalSeconds);
            for (var i = 0; i < _throughput.Count; i++)
            {
                _throughput[i].Add(i < progress.Workloads.Count ? progress.Workloads[i].Throughput : double.NaN);
            }

            _cpuTemperature.Add(progress.CpuTemperatureC ?? double.NaN);
            _gpuTemperature.Add(progress.GpuTemperatureC ?? double.NaN);
            _frequency.Add(progress.CpuFrequencyMHz ?? double.NaN);
        }

        if (Interlocked.Exchange(ref _posted, 1) == 0)
        {
            Dispatcher.UIThread.Post(ApplyLive, DispatcherPriority.Background);
        }
    }

    private void ApplyLive()
    {
        Volatile.Write(ref _posted, 0);
        ShowLive();
    }

    private void ShowLive()
    {
        if (Volatile.Read(ref _latest) is not { } p)
        {
            return;
        }

        var l = Tr.Instance.Localizer;
        Percent = Math.Clamp(p.Fraction * 100, 0, 100);
        ElapsedText = Fmt.Duration(p.Elapsed);
        var left = p.Duration - p.Elapsed;
        RemainingText = Fmt.Duration(left > TimeSpan.Zero ? left : TimeSpan.Zero);
        if (!IsStopping)
        {
            StatusText = Tr.F("stress.running", l.StressKind(SelectedKind?.Value ?? StressTestKind.Cpu));
        }

        LiveMessage = p.Message;
        var values = p.Workloads.Select(w => new InfoRow(w.Name, $"{Fmt.Measurement(w.Throughput)} {w.Unit}" + (w.Errors > 0 ? " · " + Tr.F("stress.errorsCount", w.Errors) : string.Empty))).ToList();
        values.Add(new(Tr.T("report.errors"), l.Number(p.Errors, 0)));
        values.Add(new(Tr.T("stress.cpuTemp"), Fmt.Temperature(p.CpuTemperatureC)));
        values.Add(new(Tr.T("stress.gpuTemp"), Fmt.Temperature(p.GpuTemperatureC)));
        values.Add(new(Tr.T("stress.frequency"), Fmt.Frequency(p.CpuFrequencyMHz)));
        values.Add(new(Tr.T("stress.usage"), p.CpuUsagePercent is { } usage ? l.Number(usage, 0) + " %" : Fmt.Unavailable));
        values.Add(new(Tr.T("stress.power"), p.CpuPowerW is { } power ? l.Number(power, 1) + " W" : Fmt.Unavailable));
        values.Add(new(Tr.T("info.thermalState"), p.ThermalState == OsThermalState.Unknown ? Fmt.Unavailable : Tr.T($"thermal.{p.ThermalState}")));
        LiveValues = values;

        var charts = new List<ChartModel>();
        lock (_times)
        {
            var x = _times.ToArray();
            var (timeTitle, timeFormat) = ChartModel.TimeAxis(x.Length > 0 ? x[^1] : 0);
            for (var i = 0; i < _throughput.Count; i++)
            {
                charts.Add(new ChartModel(_workloadNames[i], [new ChartSeries(_workloadNames[i], x, [.. _throughput[i]], i)], timeTitle, _workloadUnits[i])
                {
                    XFormat = timeFormat,
                    XIsTime = true,
                    ShowTable = false,
                });
            }

            var temperatures = new List<ChartSeries>();
            if (_cpuTemperature.Any(double.IsFinite))
            {
                temperatures.Add(new ChartSeries(Tr.T("stress.cpuTemp"), x, [.. _cpuTemperature], 0));
            }

            if (_gpuTemperature.Any(double.IsFinite))
            {
                temperatures.Add(new ChartSeries(Tr.T("stress.gpuTemp"), x, [.. _gpuTemperature], 1));
            }

            if (temperatures.Count > 0)
            {
                var references = new List<ChartReferenceLine>();
                if (_preflight?.Limits.MaxCpuTemperatureC is { } cpuLimit && _cpuTemperature.Any(double.IsFinite))
                {
                    references.Add(new ChartReferenceLine(Tr.T("stress.cpuLimit"), cpuLimit));
                }

                if (_preflight?.Limits.MaxGpuTemperatureC is { } gpuLimit && _gpuTemperature.Any(double.IsFinite))
                {
                    references.Add(new ChartReferenceLine(Tr.T("stress.gpuLimit"), gpuLimit));
                }

                charts.Add(new ChartModel(Tr.T("stress.temperatures"), temperatures, timeTitle, "°C")
                {
                    XFormat = timeFormat,
                    XIsTime = true,
                    ShowTable = false,
                    YFormat = v => Fmt.Temperature(v),
                    IncludeZero = false,
                    ReferenceLines = references,
                });
            }

            if (_frequency.Any(double.IsFinite))
            {
                charts.Add(new ChartModel(Tr.T("stress.frequency"), [new ChartSeries(Tr.T("stress.frequency"), x, [.. _frequency], 0)], timeTitle, "MHz")
                {
                    XFormat = timeFormat,
                    XIsTime = true,
                    ShowTable = false,
                    YFormat = v => Fmt.Frequency(v),
                    IncludeZero = false,
                });
            }
        }

        LiveCharts = charts;
    }

    private sealed class StressProgressSink(StressViewModel owner) : IProgress<StressProgress>
    {
        public void Report(StressProgress value) => owner.OnProgress(value);
    }
}
