using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Application.Monitoring;
using HardwareBenchmark.UI.Controls;
using HardwareBenchmark.UI.Formatting;
using HardwareBenchmark.UI.Localization;
using HardwareBenchmark.UI.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace HardwareBenchmark.UI.ViewModels;

/// <summary>Live values and statistics of one sensor.</summary>
public sealed partial class SensorRowViewModel(SensorDescriptor sensor, int index) : ObservableObject
{
    public SensorDescriptor Sensor { get; } = sensor;

    public int Index { get; } = index;

    public string Name { get; } = sensor.Device is { } device && !sensor.Name.Contains(device, StringComparison.OrdinalIgnoreCase)
        ? $"{Tr.Instance.Localizer.SensorName(sensor.Id, sensor.Name)} — {device}"
        : Tr.Instance.Localizer.SensorName(sensor.Id, sensor.Name);

    public string Source => Sensor.Source;

    [ObservableProperty]
    public partial string Current { get; private set; } = "—";

    [ObservableProperty]
    public partial string Min { get; private set; } = "—";

    [ObservableProperty]
    public partial string Max { get; private set; } = "—";

    [ObservableProperty]
    public partial string Average { get; private set; } = "—";

    /// <summary>Minimum, maximum and average on one line (narrow screens, where the table keeps only the current value).</summary>
    [ObservableProperty]
    public partial string Summary { get; private set; } = string.Empty;

    internal void Update(SensorStatistics stats, double current)
    {
        var unit = Sensor.Unit;
        Current = Fmt.Sensor(current, unit);
        Min = stats.HasValue ? Fmt.Sensor(stats.Min, unit) : "—";
        Max = stats.HasValue ? Fmt.Sensor(stats.Max, unit) : "—";
        Average = stats.HasValue ? Fmt.Sensor(stats.Average, unit) : "—";
        Summary = Tr.F("mon.summary", Min, Max, Average);
    }
}

/// <summary>Sensors of one component (CPU, GPU, memory...).</summary>
public sealed record SensorGroup(string Title, IReadOnlyList<SensorRowViewModel> Sensors);

/// <summary>A chart line: one sensor, or the sum of several sensors of one kind (all disks).</summary>
internal sealed record ChartLine(string Name, int[] Sensors);

/// <summary>Sensors charted together (same kind of value and unit); <paramref name="Hidden"/> lines are in the table only.</summary>
internal sealed record ChartGroup(string Key, string Unit, IReadOnlyList<ChartLine> Lines, int Hidden);

/// <summary>
/// Real-time monitoring. Sensors are sampled only while this page (or a measurement) holds a lease, at the chosen
/// interval; the page shows current / minimum / maximum / average values, charts (one axis per chart: sensors of the
/// same unit) and the measured sampling overhead.
/// </summary>
public sealed partial class MonitoringViewModel : PageViewModel
{
    private const int MaxSeriesPerChart = ChartTheme.SeriesSlots;

    // Per-core and per-disk activity values stay in the table: as chart lines they would hide the totals.
    private static readonly SensorKind[] TableOnlyKinds = [SensorKind.CpuCoreUsage, SensorKind.CpuCoreFrequency, SensorKind.CpuThrottling, SensorKind.DiskActive];

    // Throughput of several disks is charted as one line per direction (sum of all disks); the table keeps each disk.
    private static readonly SensorKind[] TotalledKinds = [SensorKind.DiskRead, SensorKind.DiskWrite];
    private readonly MonitoringService _monitoring;
    private readonly SettingsService _settings;
    private readonly ILogger _logger;
    private MonitoringLease? _lease;
    private IReadOnlyList<SensorRowViewModel> _rows = [];
    private IReadOnlyList<ChartGroup> _chartGroups = [];
    private int _posted;
    private bool _active;
    private double[] _times = [];
    private double[] _values = [];

    public MonitoringViewModel(MonitoringService monitoring, SettingsService settings, ILogger<MonitoringViewModel>? logger = null)
    {
        _monitoring = monitoring;
        _settings = settings;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
        Intervals = [.. new[] { 250, 500, 1000, 2000, 5000 }.Select(ms => new Choice<int>(ms, () => Fmt.Interval(TimeSpan.FromMilliseconds(ms))))];
        Windows = [.. new[] { 60, 300, 900, 3600 }.Select(s => new Choice<int>(s, () => Fmt.Minutes(TimeSpan.FromSeconds(s))))];
        SelectedWindow = Windows[1];
        Tr.Instance.LanguageChanged += (_, _) =>
        {
            BuildGroups();
            Refresh();
        };
    }

    public IReadOnlyList<Choice<int>> Intervals { get; }

    public Choice<int>? SelectedInterval
    {
        get => Intervals.Find(_settings.Current.MonitoringIntervalMs) ?? Intervals[2];
        set
        {
            if (value is not null && value.Value != _settings.Current.MonitoringIntervalMs)
            {
                _settings.Update(s => s with { MonitoringIntervalMs = value.Value });
                OnPropertyChanged();
                if (_active)
                {
                    _ = RestartAsync();
                }
            }
        }
    }

    public IReadOnlyList<Choice<int>> Windows { get; }

    [ObservableProperty]
    public partial Choice<int>? SelectedWindow { get; set; }

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<SensorGroup> Groups { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ChartModel> Charts { get; private set; } = [];

    [ObservableProperty]
    public partial bool HasSensors { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<string> Diagnostics { get; private set; } = [];

    public bool HasDiagnostics => Diagnostics.Count > 0;

    [ObservableProperty]
    public partial string Overhead { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string? Error { get; private set; }

    public override async void OnNavigatedTo(object? parameter)
    {
        _active = true;
        await StartAsync();
    }

    public override void OnNavigatedFrom()
    {
        _active = false;
        Stop();
    }

    [RelayCommand]
    private void ResetStatistics()
    {
        _monitoring.ResetStatistics();
        Refresh();
    }

    partial void OnDiagnosticsChanged(IReadOnlyList<string> value) => OnPropertyChanged(nameof(HasDiagnostics));

    partial void OnSelectedWindowChanged(Choice<int>? value) => Refresh();

    private async Task RestartAsync()
    {
        Stop();
        await StartAsync();
    }

    private async Task StartAsync()
    {
        IsLoading = _rows.Count == 0;
        try
        {
            await _monitoring.InitializeAsync();
            if (!_active)
            {
                return;
            }

            if (_rows.Count == 0)
            {
                _rows = _monitoring.Sensors.Select((s, i) => new SensorRowViewModel(s, i)).ToList();
                BuildGroups();
            }

            Diagnostics = _monitoring.Diagnostics;
            HasSensors = _rows.Count > 0;
            if (!HasSensors)
            {
                return;
            }

            _monitoring.FrameAvailable += OnFrame;
            _lease = await _monitoring.AcquireAsync(new MonitoringRequest { Interval = TimeSpan.FromMilliseconds(_settings.Current.MonitoringIntervalMs) });
            if (!_active)
            {
                Stop();
                return;
            }

            Refresh();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Monitoring could not start");
            Error = Tr.F("error.monitoring", ex.Message);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void Stop()
    {
        _monitoring.FrameAvailable -= OnFrame;
        _lease?.Dispose();
        _lease = null;
    }

    private void BuildGroups()
    {
        Groups = _rows
            .GroupBy(r => Component(r.Sensor.Kind))
            .OrderBy(g => g.Key)
            .Select(g => new SensorGroup(Tr.T($"mon.group.{g.Key}"), g.ToList()))
            .ToList();
        var groups = new List<ChartGroup>();
        foreach (var group in _rows
            .Where(r => !TableOnlyKinds.Contains(r.Sensor.Kind))
            .GroupBy(r => (Key: ChartKey(r.Sensor), r.Sensor.Unit))
            .OrderBy(g => g.Key.Key, StringComparer.Ordinal))
        {
            var lines = new List<ChartLine>();
            foreach (var kind in group.GroupBy(r => r.Sensor.Kind))
            {
                if (TotalledKinds.Contains(kind.Key) && kind.Count() > 1)
                {
                    lines.Add(new ChartLine(Tr.T($"mon.total.{kind.Key}"), [.. kind.Select(r => r.Index)]));
                }
                else
                {
                    lines.AddRange(kind.Select(r => new ChartLine(r.Name, [r.Index])));
                }
            }

            // Colors are never reused within a chart: sensors past the palette are listed in the table only.
            groups.Add(new ChartGroup(group.Key.Key, group.Key.Unit, [.. lines.Take(MaxSeriesPerChart)], Math.Max(0, lines.Count - MaxSeriesPerChart)));
        }

        _chartGroups = groups;
    }

    private void OnFrame(object? sender, MonitoringFrame frame)
    {
        if (Interlocked.Exchange(ref _posted, 1) == 0)
        {
            Dispatcher.UIThread.Post(() =>
            {
                Volatile.Write(ref _posted, 0);
                if (_active)
                {
                    Refresh();
                }
            }, DispatcherPriority.Background);
        }
    }

    private void Refresh()
    {
        if (_rows.Count == 0)
        {
            return;
        }

        var latest = _monitoring.Latest;
        foreach (var row in _rows)
        {
            row.Update(_monitoring.GetStatistics(row.Index), latest?[row.Index] ?? double.NaN);
        }

        var interval = _lease?.Interval ?? TimeSpan.FromMilliseconds(_settings.Current.MonitoringIntervalMs);
        var window = SelectedWindow?.Value ?? 300;
        var capacity = Math.Min(_monitoring.HistoryCapacity, (int)Math.Ceiling(window / interval.TotalSeconds) + 2);
        if (_times.Length != capacity)
        {
            _times = new double[capacity];
            _values = new double[capacity];
        }

        var l = Tr.Instance.Localizer;
        var charts = new List<ChartModel>();
        var (timeTitle, timeFormat) = ChartModel.TimeAxis(window);
        foreach (var (key, unit, lines, hidden) in _chartGroups)
        {
            var series = new List<ChartSeries>();
            for (var i = 0; i < lines.Count; i++)
            {
                var sensors = lines[i].Sensors;
                var count = sensors.Length == 1 ? _monitoring.CopyHistory(sensors[0], _times, _values) : _monitoring.CopyHistoryTotal(sensors, _times, _values);
                if (count >= 2 && HasFiniteValue(_values.AsSpan(0, count)))
                {
                    series.Add(new ChartSeries(lines[i].Name, _times[..count], _values[..count], i));
                }
            }

            if (series.Count > 0)
            {
                charts.Add(new ChartModel(Tr.T($"mon.chart.{key}"), series, timeTitle, unit)
                {
                    Note = hidden > 0 ? Tr.F("mon.moreInTable", hidden) : null,
                    XWindow = window,
                    ShowTable = false,
                    XFormat = timeFormat,
                    XIsTime = true,
                    YFormat = v => Fmt.Sensor(v, unit),
                    IncludeZero = unit is "%" or "W" or "MB/s" or "GiB" or "MiB" or "RPM",
                    YMaximum = unit == "%" ? 100 : null,
                });
            }
        }

        Charts = charts;
        var overhead = _monitoring.Overhead;
        Overhead = Tr.F("mon.overhead", l.Number(overhead.AverageSampleMilliseconds, 2), l.Number(overhead.PercentOfOneCore, 3), Fmt.Interval(overhead.Interval), l.Number(overhead.Samples, 0));
    }

    private static bool HasFiniteValue(ReadOnlySpan<double> values)
    {
        foreach (var value in values)
        {
            if (double.IsFinite(value))
            {
                return true;
            }
        }

        return false;
    }

    private static int Component(SensorKind kind) => kind switch
    {
        SensorKind.CpuUsage or SensorKind.CpuCoreUsage or SensorKind.CpuFrequency or SensorKind.CpuCoreFrequency
            or SensorKind.CpuTemperature or SensorKind.CpuPower or SensorKind.CpuThrottling => 0,
        SensorKind.GpuUsage or SensorKind.GpuFrequency or SensorKind.GpuTemperature or SensorKind.GpuPower or SensorKind.GpuMemoryUsed => 1,
        SensorKind.MemoryUsed or SensorKind.MemoryLoad => 2,
        SensorKind.DiskRead or SensorKind.DiskWrite or SensorKind.DiskActive => 3,
        SensorKind.BatteryCharge or SensorKind.BatteryPower => 4,
        _ => 5,
    };

    private static string ChartKey(SensorDescriptor sensor) => sensor.Kind switch
    {
        SensorKind.BatteryCharge => "battery",
        _ => sensor.Unit switch
        {
            "%" => "load",
            "MHz" => "frequency",
            "°C" => "temperature",
            "W" => "power",
            "MB/s" => "disk",
            "GiB" => "memory",
            "MiB" => "gpuMemory",
            "RPM" => "fans",
            _ => "other",
        },
    };
}
