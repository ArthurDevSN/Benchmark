using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using HardwareBenchmark.Application.Reports;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.Infrastructure.Settings;
using HardwareBenchmark.UnitTests;

namespace HardwareBenchmark.IntegrationTests.Cli;

/// <summary>The command-line tool as a user runs it: a separate process, its exit codes, stdout and stderr.</summary>
public sealed class CliTests : IDisposable
{
    private readonly TempDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Export(string name, params BenchmarkRun[] runs)
    {
        var path = _directory.File(name);
        using var file = File.Create(path);
        ReportSerializer.Write(file, runs);
        return path;
    }

    [Fact]
    public async Task Compare_OfTwoReportFiles_PrintsTheRelativeDifference()
    {
        var a = Export("a.json", Runs.Sealed(TestData.Start));
        var b = Export("b.json", Runs.Sealed(TestData.Start.AddDays(1), factor: 1.2));

        var result = await CliProcess.RunAsync(["compare", a, b, "--json", "--data-dir", _directory.File("data")], Ct);

        Assert.True(result.ExitCode == 0, result.ToString());
        var json = JsonNode.Parse(result.Output)!;
        Assert.Equal(2, json["runs"]!.AsArray().Count);
        Assert.All(json["runs"]!.AsArray(), r => Assert.Equal("Valid", r!["integrity"]!.GetValue<string>()));
        var integer = json["tests"]!.AsArray().Single(t => t!["key"]!.GetValue<string>().StartsWith("cpu.st.integer@1", StringComparison.Ordinal))!;
        Assert.True(integer["comparable"]!.GetValue<bool>());
        Assert.Equal(20, integer["values"]![1]!["differencePercent"]!.GetValue<double>(), 3);
        var singleCore = json["scores"]!.AsArray().Single(s => s!["key"]!.GetValue<string>() == "CpuSingleCore")!;
        Assert.Equal(20, singleCore["values"]![1]!["differencePercent"]!.GetValue<double>(), 3);
    }

    [Fact]
    public async Task Compare_RefusesAModifiedFile_UnlessAllowed()
    {
        var a = Export("a.json", Runs.Sealed(TestData.Start));
        var edited = ReportSerializer.Transform(Runs.Sealed(TestData.Start.AddDays(1)), root =>
        {
            var samples = root["tests"]![0]!["samples"]!.AsArray();
            samples[1] = samples[1]!.GetValue<double>() * 3;
        });
        var b = Export("b.json", edited);

        var refused = await CliProcess.RunAsync(["compare", a, b, "--data-dir", _directory.File("data")], Ct);
        var allowed = await CliProcess.RunAsync(["compare", a, b, "--allow-modified", "--json", "--data-dir", _directory.File("data")], Ct);

        Assert.True(refused.ExitCode == 5, refused.ToString());
        Assert.Contains("--allow-modified", refused.Error, StringComparison.Ordinal);
        Assert.True(allowed.ExitCode == 0, allowed.ToString());
        Assert.Equal("Mismatch", JsonNode.Parse(allowed.Output)!["runs"]![1]!["integrity"]!.GetValue<string>());
    }

    [Fact]
    public async Task Info_PrintsTheHardwareOfThisMachine_AsJson()
    {
        var result = await CliProcess.RunAsync(["info", "--json", "--data-dir", _directory.File("data")], Ct);

        Assert.True(result.ExitCode == 0, result.ToString());
        var json = JsonNode.Parse(result.Output)!;
        Assert.True(json["cpu"]!["logicalProcessors"]!.GetValue<int>() >= 1, result.Output);
        Assert.Null(json["system"]?["hostName"]);
    }

    [Fact]
    public async Task Run_OfOneQuickTest_StoresNothingWithNoSave_AndPrintsASealedResult()
    {
        var data = _directory.File("data");
        var result = await CliProcess.RunAsync(["run", "cpu", "--preset", "quick", "--filter", "cpu.st.integer", "--no-save", "--no-telemetry", "--json", "--data-dir", data], Ct);

        Assert.True(result.ExitCode == 0, result.ToString());
        var run = ReportSerializer.Deserialize(result.Output);
        var test = Assert.Single(run.Tests);
        Assert.Equal("cpu.st.integer", test.TestId);
        Assert.Equal(TestOutcome.Completed, test.Outcome);
        Assert.True(test.Value > 0);
        Assert.Equal(IntegrityStatus.Valid, ReportSerializer.VerifyIntegrity(run));

        var history = await CliProcess.RunAsync(["history", "list", "--json", "--data-dir", data], Ct);
        Assert.True(history.ExitCode == 0, history.ToString());
        Assert.True(string.IsNullOrWhiteSpace(history.Output), history.ToString());
    }

    [Theory]
    [InlineData("frobnicate")]
    [InlineData("run", "cpu", "--threads", "0")]
    [InlineData("stress", "cpu", "--duration", "-5")]
    [InlineData("run", "cpu", "--storage-size-mib", "1")]
    public async Task InvalidUsage_ExitsWithCode2(params string[] args)
    {
        var result = await CliProcess.RunAsync([.. args, "--data-dir", _directory.File("data")], Ct);
        Assert.True(result.ExitCode == 2, result.ToString());
    }

    [Fact]
    public async Task StressShorterThanTheMinimum_IsRefusedBeforeAnyLoad()
    {
        var result = await CliProcess.RunAsync(["stress", "cpu", "--duration", "5s", "--no-save", "--data-dir", _directory.File("data")], Ct);

        Assert.True(result.ExitCode == 1, result.ToString());
        Assert.Contains("minimum duration", result.Error, StringComparison.OrdinalIgnoreCase);
    }
}

internal sealed record CliResult(int ExitCode, string Output, string Error)
{
    public override string ToString() => $"exit code {ExitCode}\n--- stdout ---\n{Output}\n--- stderr ---\n{Error}";
}

/// <summary>Runs the built command-line tool (hardwarebenchmark.dll) with the same .NET runtime as the tests.</summary>
internal static class CliProcess
{
    private const string AssemblyName = "hardwarebenchmark.dll";

    public static async Task<CliResult> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(DotnetHost())
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(CliAssembly());
        foreach (var arg in args)
        {
            start.ArgumentList.Add(arg);
        }

        start.Environment["NO_COLOR"] = "1";
        start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        using var process = Process.Start(start)!;
        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var error = process.StandardError.ReadToEndAsync(cancellationToken);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // What the tool printed and logged before it was stopped tells where it stood.
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(CancellationToken.None);
            throw new TimeoutException(
                $"'hardwarebenchmark {string.Join(' ', args)}' did not exit within {Timeout.TotalMinutes:F0} minutes.\n" +
                $"--- stdout ---\n{await output}\n--- stderr ---\n{await error}\n--- log ---\n{LogTail(args)}");
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        return new CliResult(process.ExitCode, await output, await error);
    }

    private static TimeSpan Timeout => TimeSpan.FromMinutes(3);

    /// <summary>The last lines of the newest log file of the tool's data directory (--data-dir), if any.</summary>
    private static string LogTail(IReadOnlyList<string> args)
    {
        var index = args.ToList().IndexOf("--data-dir");
        var logs = index >= 0 && index + 1 < args.Count ? AppPaths.LogDirectory(args[index + 1]) : null;
        if (logs is null || !Directory.Exists(logs))
        {
            return "(no log)";
        }

        var newest = new DirectoryInfo(logs).GetFiles("*.log").OrderBy(f => f.LastWriteTimeUtc).LastOrDefault();
        if (newest is null)
        {
            return "(no log)";
        }

        using var stream = new FileStream(newest.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        var lines = reader.ReadToEnd().Split('\n');
        return string.Join('\n', lines.TakeLast(40));
    }

    private static string DotnetHost()
    {
        // <dotnet root>/shared/Microsoft.NETCore.App/<version>/ -> <dotnet root>/dotnet
        var root = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", ".."));
        var host = Path.Combine(root, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
        return File.Exists(host) ? host : "dotnet";
    }

    private static string CliAssembly()
    {
        var local = Path.Combine(AppContext.BaseDirectory, AssemblyName);
        if (File.Exists(local) && File.Exists(Path.ChangeExtension(local, ".runtimeconfig.json")))
        {
            return local;
        }

        // The tool's own build output, with the configuration of this test build (bin/<configuration>/<tfm>/).
        var output = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
        var framework = output.Name;
        var configuration = output.Parent!.Name;
        for (var directory = output; directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "src", "HardwareBenchmark.CLI", "bin", configuration, framework, AssemblyName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException("The command-line tool was not built.", AssemblyName);
    }
}
