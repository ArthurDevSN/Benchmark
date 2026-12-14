using System.Security.Cryptography;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.Engine.Abstractions;
using HardwareBenchmark.Engine.Storage;
using TestResult = HardwareBenchmark.Domain.Results.TestResult;

namespace HardwareBenchmark.EngineTests.Storage;

/// <summary>
/// The storage tests only ever touch files they created, in their own folder, and remove them when they finish or are
/// cancelled. These tests run the real I/O code on the disk that holds the system temp folder.
/// </summary>
public sealed class StorageSafetyTests : IDisposable
{
    private const long FileSize = StorageSession.MinimumFileSizeBytes;

    private readonly string _target = Path.Combine(Path.GetTempPath(), "hb-storage-tests-" + Guid.NewGuid().ToString("N"));
    private readonly EngineEnvironment _environment = EngineEnvironment.Detect();
    private readonly ExecutionProfile _profile = ExecutionProfile.For(BenchmarkMode.Quick);

    public StorageSafetyTests() => Directory.CreateDirectory(_target);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_target, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private string TestFolder => Path.Combine(_target, StorageSession.CustomFolderName);

    private StorageTestPlan CreatePlan() =>
        StorageTestCatalog.Create(_profile, _environment, new StorageTestOptions { TargetDirectory = _target, FileSizeBytes = FileSize });

    private Task<TestResult> RunAsync(StorageTestPlan plan, string id, CancellationToken cancellationToken) =>
        plan.Tests.Single(t => t.Definition.Id == id).RunAsync(new TestExecutionContext
        {
            Profile = _profile,
            Environment = _environment,
            CancellationToken = cancellationToken,
            Storage = new StorageTestOptions { TargetDirectory = _target, FileSizeBytes = FileSize },
        });

    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    [Fact]
    public async Task FinishedTests_LeaveNoFile_AndDoNotTouchOtherFiles()
    {
        var personal = Path.Combine(_target, "personal.txt");
        await File.WriteAllTextAsync(personal, "my own data", TestContext.Current.CancellationToken);
        var before = (Hash(personal), File.GetLastWriteTimeUtc(personal));

        using (var plan = CreatePlan())
        {
            Assert.True(plan.Session.Availability.IsSupported, plan.Session.Availability.Reason);
            var read = await RunAsync(plan, "storage.seq.read", TestContext.Current.CancellationToken);
            var write = await RunAsync(plan, "storage.seq.write", TestContext.Current.CancellationToken);

            Assert.Equal(TestOutcome.Completed, read.Outcome);
            Assert.Equal(TestOutcome.Completed, write.Outcome);
            Assert.NotEqual(ValidationStatus.Failed, read.Validation);
            Assert.True(read.Value > 0 && write.Value > 0);
            Assert.True(plan.Session.BytesWritten <= plan.Session.WriteBudgetBytes, $"{plan.Session.BytesWritten} > {plan.Session.WriteBudgetBytes}");
            Assert.NotEmpty(Directory.GetFiles(TestFolder, StorageSession.FilePrefix + "*"));
        }

        Assert.False(Directory.Exists(TestFolder));
        Assert.Equal(before, (Hash(personal), File.GetLastWriteTimeUtc(personal)));
        Assert.Equal([personal], Directory.GetFileSystemEntries(_target));
    }

    [Fact]
    public async Task CancelledTest_LeavesNoFile()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using (var plan = CreatePlan())
        {
            var running = RunAsync(plan, "storage.rnd4k.write.qd32", cancellation.Token);
            await Task.Delay(TimeSpan.FromMilliseconds(500), TestContext.Current.CancellationToken);
            await cancellation.CancelAsync();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));
        }

        Assert.False(Directory.Exists(TestFolder));
    }

    [Fact]
    public async Task FilesThatDoNotBelongToTheSession_AreNeverDeleted()
    {
        Directory.CreateDirectory(TestFolder);
        var userFile = Path.Combine(TestFolder, "user-file.dat");
        var otherInstance = Path.Combine(TestFolder, StorageSession.FilePrefix + "in-use-by-another-instance" + StorageSession.FileExtension);
        var leftover = Path.Combine(TestFolder, StorageSession.FilePrefix + "left-over-from-a-crash" + StorageSession.FileExtension);
        foreach (var path in new[] { userFile, otherInstance, leftover })
        {
            await File.WriteAllTextAsync(path, "x", TestContext.Current.CancellationToken);
        }

        File.SetLastWriteTimeUtc(leftover, DateTime.UtcNow.AddHours(-2));

        using (var plan = CreatePlan())
        {
            Assert.Throws<InvalidOperationException>(() => plan.Session.DeleteFile(userFile));
            await RunAsync(plan, "storage.seq.read", TestContext.Current.CancellationToken);
        }

        // Only the stale test file (named like ours, older than 10 minutes) was removed.
        Assert.True(File.Exists(userFile));
        Assert.True(File.Exists(otherInstance));
        Assert.False(File.Exists(leftover));
        Assert.Equal(2, Directory.GetFiles(TestFolder).Length);
    }

    [Fact]
    public async Task SkippedWriteTest_GivesBackItsClaimOnlyOnce()
    {
        // 8 MiB of budget past the test file: the write test's share is below its minimum grant, so it is skipped.
        using var plan = StorageTestCatalog.Create(_profile, _environment,
            new StorageTestOptions { TargetDirectory = _target, FileSizeBytes = FileSize, WriteBudgetBytes = FileSize + (8L << 20) });

        var write = await RunAsync(plan, "storage.seq.write", TestContext.Current.CancellationToken);

        Assert.Equal(TestOutcome.Skipped, write.Outcome);
        Assert.Equal(0, plan.Session.BytesWritten);
        Assert.Equal(plan.Session.WriteBudgetBytes, plan.Session.ClaimBudget(long.MaxValue));
    }

    [Fact]
    public void FailedDataFileClaim_GivesBackThePartialClaim()
    {
        // The budget holds the test file and nothing more: after another claim, the file no longer fits.
        using (var plan = StorageTestCatalog.Create(_profile, _environment,
            new StorageTestOptions { TargetDirectory = _target, FileSizeBytes = FileSize, WriteBudgetBytes = FileSize }))
        {
            Assert.True(plan.Session.Availability.IsSupported, plan.Session.Availability.Reason);
            Assert.Equal(1L << 20, plan.Session.ClaimBudget(1L << 20));

            Assert.Throws<InvalidOperationException>(() => plan.Session.GetDataFile(TestContext.Current.CancellationToken));

            Assert.Equal(1L << 20, plan.Session.BytesWritten);
            Assert.Empty(Directory.GetFiles(TestFolder));
        }

        Assert.False(Directory.Exists(TestFolder));
    }

    [Fact]
    public void FileSize_IsRoundedAndNeverBelowTheMinimum_AndTheReserveIsKept()
    {
        using var small = StorageTestCatalog.Create(_profile, _environment, new StorageTestOptions { TargetDirectory = _target, FileSizeBytes = 1 });
        Assert.Equal(StorageSession.MinimumFileSizeBytes, small.Session.FileSizeBytes);
        Assert.False(Directory.Exists(TestFolder));

        using var huge = StorageTestCatalog.Create(_profile, _environment, new StorageTestOptions { TargetDirectory = _target, FileSizeBytes = long.MaxValue / 4 });
        if (huge.Session.VolumeFreeBytes is { } free && huge.Session.Availability.IsSupported)
        {
            // Reduced so that the file, half of it again and the reserve fit in the free space.
            Assert.True(huge.Session.FileSizeBytes * 3 / 2 <= free - StorageSession.ReserveBytes(huge.Session.VolumeTotalBytes ?? 0));
            Assert.Contains(huge.Session.Warnings, w => w.Contains("free space", StringComparison.Ordinal));
        }
    }
}
