using System.CommandLine;
using System.Globalization;
using System.Threading.Channels;
using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Application.Monitoring;
using HardwareBenchmark.Cli.Output;

namespace HardwareBenchmark.Cli.Commands;

internal static class MonitorCommand
{
    private static readonly SensorKind[] SummaryKinds =
    [
        SensorKind.CpuUsage, SensorKind.CpuFrequency, SensorKind.CpuTemperature, SensorKind.CpuPower,
        SensorKind.GpuUsage, SensorKind.GpuTemperature, SensorKind.GpuPower, SensorKind.MemoryLoad, SensorKind.BatteryCharge,
    ];

    public static Command Create()
    {
        var interval = new Option<int>("--interval") { Description = "Sampling interval in milliseconds (250 to 10000).", DefaultValueFactory = _ => 1000 };
        interval.Validators.Add(r =>
        {
            if (r.GetValueOrDefault<int>() is < 250 or > 10_000)
            {
                r.AddError("--interval must be between 250 and 10000 ms.");
            }
        });
        var duration = new Option<string?>("--duration", "-d") { Description = "Stop after this time (\"30s\", \"5m\"; a bare number is minutes). Default: until Ctrl+C." };
        duration.Validators.Add(r =>
        {
            if (r.GetValueOrDefault<string?>() is { } text && !Formats.TryParseDuration(text, out _))
            {
                r.AddError("--duration must be a positive duration of at most 30 days, such as 30s, 5m or 1h.");
            }
        });
        var csv = new Option<bool>("--csv") { Description = "Print every sensor as CSV on stdout (one row per sample; invariant number format)." };
        var command = new Command("monitor", "Show live sensor readings, then the current / minimum / maximum / average of each sensor.");
        command.Options.Add(interval);
        command.Options.Add(duration);
        command.Options.Add(csv);
        command.SetAction(async (result, cancellationToken) =>
        {
            await using var cli = GlobalOptions.Open(result);
            var monitoring = cli.Get<MonitoringService>();
            await monitoring.InitializeAsync(cancellationToken).ConfigureAwait(false);
            var sensors = monitoring.Sensors;
            if (sensors.Count == 0)
            {
                ConsoleUi.Error("No sensors are readable on this device.");
                foreach (var diagnostic in monitoring.Diagnostics)
                {
                    ConsoleUi.Note($"  - {diagnostic}");
                }

                return ExitCodes.Error;
            }

            var asCsv = result.GetValue(csv);
            var frames = Channel.CreateBounded<MonitoringFrame>(new BoundedChannelOptions(64) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
            void OnFrame(object? sender, MonitoringFrame frame) => frames.Writer.TryWrite(frame);

            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            if (Formats.TryParseDuration(result.GetValue(duration), out var length))
            {
                stop.CancelAfter(length);
            }

            if (asCsv)
            {
                Console.Out.WriteLine(string.Join(",", new[] { "timestamp", "elapsed_s" }.Concat(sensors.Select(s => Csv($"{Formats.SensorLabel(s)} ({s.Unit})")))));
            }
            else
            {
                ConsoleUi.Note($"Monitoring {sensors.Count} sensors every {result.GetValue(interval)} ms. Press Ctrl+C to stop.");
            }

            var columns = SummaryKinds.Select(k => (Kind: k, Index: monitoring.IndexOf(k))).Where(c => c.Index >= 0).ToList();
            monitoring.ResetStatistics();
            monitoring.FrameAvailable += OnFrame;
            try
            {
                using var lease = await monitoring.AcquireAsync(new MonitoringRequest { Interval = TimeSpan.FromMilliseconds(result.GetValue(interval)) }, cancellationToken).ConfigureAwait(false);
                await foreach (var frame in frames.Reader.ReadAllAsync(stop.Token).ConfigureAwait(false))
                {
                    if (asCsv)
                    {
                        Console.Out.WriteLine(string.Join(",", new[] { frame.Timestamp.ToString("O", CultureInfo.InvariantCulture), frame.ElapsedSeconds.ToString("0.###", CultureInfo.InvariantCulture) }
                            .Concat(frame.Values.Select(v => double.IsNaN(v) ? string.Empty : v.ToString("R", CultureInfo.InvariantCulture)))));
                    }
                    else
                    {
                        var parts = columns.Select(c => $"{sensors[c.Index].Name} {(double.IsNaN(frame[c.Index]) ? "-" : Formats.Measurement(frame[c.Index]))} {sensors[c.Index].Unit}");
                        ConsoleUi.Line($"{frame.Timestamp.ToLocalTime():HH:mm:ss}  {string.Join(" · ", parts)}");
                    }
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
            }
            finally
            {
                monitoring.FrameAvailable -= OnFrame;
            }

            if (!asCsv)
            {
                ConsoleUi.Heading("Statistics");
                ConsoleUi.Table(
                    ["Sensor", "Current", "Min", "Max", "Average", "Unit", "Samples"],
                    sensors.Select((s, i) => (s, statistics: monitoring.GetStatistics(i))).Where(x => x.statistics.HasValue).Select(x => (IReadOnlyList<string>)
                    [
                        Formats.SensorLabel(x.s),
                        Formats.Measurement(x.statistics.Current),
                        Formats.Measurement(x.statistics.Min),
                        Formats.Measurement(x.statistics.Max),
                        Formats.Measurement(x.statistics.Average),
                        x.s.Unit,
                        x.statistics.Count.ToString(CultureInfo.InvariantCulture),
                    ]),
                    new HashSet<int> { 1, 2, 3, 4, 6 });
                var overhead = monitoring.Overhead;
                ConsoleUi.Line($"  Sampling cost: {overhead.AverageSampleMilliseconds:0.###} ms per sample ({overhead.PercentOfOneCore:0.###} % of one core).");
            }

            return cancellationToken.IsCancellationRequested ? ExitCodes.Cancelled : ExitCodes.Success;
        });
        return command;
    }

    private static string Csv(string text) => text.Contains(',') || text.Contains('"') ? "\"" + text.Replace("\"", "\"\"") + "\"" : text;
}
