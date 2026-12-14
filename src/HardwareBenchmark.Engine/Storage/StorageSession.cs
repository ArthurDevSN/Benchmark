using System.Globalization;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Engine.Abstractions;
using HardwareBenchmark.Engine.Memory;
using HardwareBenchmark.Engine.Runtime;
using Microsoft.Win32.SafeHandles;

namespace HardwareBenchmark.Engine.Storage;

/// <summary>
/// State shared by the storage tests of one run. Safety rules:
/// <list type="bullet">
/// <item>Every file lives in a folder owned by the application and is created with <see cref="FileMode.CreateNew"/>
/// under a random name (<c>hb-storage-&lt;guid&gt;*.tmp</c>): existing files are never opened, modified or overwritten.</item>
/// <item>Free space is checked first and a reserve is always left untouched.</item>
/// <item>The bytes written by the whole run never exceed <see cref="WriteBudgetBytes"/>.</item>
/// <item>Every file created is deleted on dispose (completion, failure or cancellation). Leftovers of an earlier
/// crash are removed at the next run, only inside the application folder and only when they match the naming pattern.</item>
/// </list>
/// </summary>
public sealed unsafe class StorageSession : IDisposable
{
    public const string FilePrefix = "hb-storage-";
    public const string FileExtension = ".tmp";
    public const string DefaultFolderName = "StorageTest";
    public const string CustomFolderName = "HardwareBenchmark-StorageTest";
    public const long MinimumFileSizeBytes = 64L << 20;
    public const long MobileMaxFileSizeBytes = 256L << 20;
    public const long MobileMaxWriteBudgetBytes = 2L << 30;
    private const long SizeGranularity = 4L << 20;
    private const ulong PatternSeed = 0x5707_A6E0_DA7A_0001UL;

    private readonly Lock _gate = new();
    private readonly Lock _creationGate = new();
    private readonly List<string> _createdFiles = [];
    private readonly Action<string>? _log;
    private readonly bool _requestBypass;
    private NativeBuffer? _pattern;
    private StorageDataFile? _dataFile;
    private long _written;
    private bool _disposed;

    public StorageSession(ExecutionProfile profile, EngineEnvironment environment, StorageTestOptions options, Action<string>? log = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(options);
        _log = log;
        _requestBypass = options.UseDirectIo;
        IsMobile = environment.IsMobile;
        IsCustomTarget = !string.IsNullOrWhiteSpace(options.TargetDirectory);
        Directory = IsCustomTarget
            ? Path.Combine(Path.GetFullPath(options.TargetDirectory!), CustomFolderName)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), "HardwareBenchmark", DefaultFolderName);

        var requestedSize = options.FileSizeBytes ?? profile.StorageFileSizeBytes;
        var budget = options.WriteBudgetBytes ?? profile.StorageWriteBudgetBytes;
        if (IsMobile)
        {
            requestedSize = Math.Min(requestedSize, MobileMaxFileSizeBytes);
            budget = Math.Min(budget, MobileMaxWriteBudgetBytes);
        }

        requestedSize = Math.Max(MinimumFileSizeBytes, requestedSize / SizeGranularity * SizeGranularity);
        PatternBytes = IsMobile ? 16L << 20 : 64L << 20;
        var warnings = new List<string>();

        try
        {
            var probe = NearestExistingDirectory(Directory);
            var drive = new DriveInfo(probe);
            FileSystem = drive.DriveFormat;
            DriveKind = drive.DriveType;
            VolumeTotalBytes = drive.TotalSize;
            VolumeFreeBytes = drive.AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            warnings.Add($"Free space could not be determined ({ex.Message}).");
        }

        var fileSize = requestedSize;
        if (VolumeFreeBytes is { } free)
        {
            var reserve = ReserveBytes(VolumeTotalBytes ?? 0);
            var usable = free - reserve;
            if (usable < fileSize + (fileSize / 2))
            {
                fileSize = Math.Max(0, usable / 2 / SizeGranularity * SizeGranularity);
                if (fileSize >= MinimumFileSizeBytes)
                {
                    warnings.Add(string.Create(CultureInfo.InvariantCulture, $"Test file reduced to {fileSize >> 20} MiB because of limited free space."));
                }
            }

            if (fileSize < MinimumFileSizeBytes)
            {
                Availability = TestAvailability.Unsupported(string.Create(CultureInfo.InvariantCulture,
                    $"Not enough free space: {free >> 20} MiB free, at least {(MinimumFileSizeBytes * 3 / 2 + reserve) >> 20} MiB needed (including a {reserve >> 20} MiB reserve that is never used)."));
            }
        }

        if (DriveKind is DriveType.Ram || FileSystem is "tmpfs" or "ramfs")
        {
            warnings.Add("The target is a RAM-backed file system: results do not measure a storage device and are not scored.");
            IsRamBacked = true;
        }

        if (DriveKind is DriveType.Network)
        {
            warnings.Add("The target is a network file system: results include network latency and bandwidth.");
        }

        FileSizeBytes = fileSize;
        WriteBudgetBytes = Math.Max(budget, fileSize);
        Warnings = warnings;
    }

    public string Directory { get; }
    public bool IsCustomTarget { get; }
    public bool IsMobile { get; }
    public bool IsRamBacked { get; }
    public long FileSizeBytes { get; }
    public long WriteBudgetBytes { get; }
    public long BytesWritten => Interlocked.Read(ref _written);
    public long RemainingBudgetBytes => Math.Max(0, WriteBudgetBytes - BytesWritten);
    public string? FileSystem { get; }
    public DriveType? DriveKind { get; }
    public long? VolumeTotalBytes { get; }
    public long? VolumeFreeBytes { get; }
    public TestAvailability Availability { get; } = TestAvailability.Supported;
    public IReadOnlyList<string> Warnings { get; }

    /// <summary>Size of the random data pattern; file content at offset <c>o</c> is <c>pattern[o mod PatternBytes]</c>.</summary>
    public long PatternBytes { get; }

    /// <summary>Incompressible pseudo-random data. Allocated on first use.</summary>
    public byte* Pattern
    {
        get
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                if (_pattern is null)
                {
                    var buffer = new NativeBuffer(PatternBytes);
                    var random = new DeterministicRandom(PatternSeed);
                    random.Fill(new Span<byte>(buffer.Pointer, checked((int)PatternBytes)));
                    _pattern = buffer;
                }

                return _pattern.Pointer;
            }
        }
    }

    /// <summary>Pointer to the pattern bytes expected at <paramref name="fileOffset"/> (block-aligned offsets only).</summary>
    public byte* PatternAt(long fileOffset) => Pattern + (fileOffset % PatternBytes);

    /// <summary>Remaining usable bytes of the write budget, reserved for one operation set.</summary>
    public long ClaimBudget(long requested)
    {
        while (true)
        {
            var written = Interlocked.Read(ref _written);
            var grant = Math.Min(requested, WriteBudgetBytes - written);
            if (grant <= 0)
            {
                return 0;
            }

            if (Interlocked.CompareExchange(ref _written, written + grant, written) == written)
            {
                return grant;
            }
        }
    }

    /// <summary>Returns the unused part of a claim.</summary>
    public void ReleaseBudget(long unused)
    {
        if (unused > 0)
        {
            Interlocked.Add(ref _written, -unused);
        }
    }

    /// <summary>The shared data file (created and filled with the pattern on first use; the fill counts against the budget).</summary>
    public StorageDataFile GetDataFile(CancellationToken cancellationToken)
    {
        lock (_creationGate)
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                if (_dataFile is not null)
                {
                    return _dataFile;
                }
            }

            return CreateDataFile(cancellationToken);
        }
    }

    private StorageDataFile CreateDataFile(CancellationToken cancellationToken)
    {
        var path = NewFilePath();
        var handle = CacheBypass.CreateNew(path, _requestBypass, out var mode);
        try
        {
            var claimed = ClaimBudget(FileSizeBytes);
            if (claimed < FileSizeBytes)
            {
                // Nothing was written: give back the partial claim so the other tests can still use it.
                ReleaseBudget(claimed);
                throw new InvalidOperationException("The storage write budget is smaller than the test file.");
            }

            FillSequential(handle, FileSizeBytes, cancellationToken);
            if (mode == CacheBypassMode.None)
            {
                CacheBypass.TryDropCache(handle);
            }

            var file = new StorageDataFile(path, handle, mode, FileSizeBytes);
            lock (_gate)
            {
                _dataFile = file;
            }

            _log?.Invoke($"Storage test file created ({FileSizeBytes >> 20} MiB, cache bypass: {CacheBypass.Describe(mode)}).");
            return file;
        }
        catch
        {
            handle.Dispose();
            DeleteFile(path);
            throw;
        }
    }

    /// <summary>A new unique path in the application folder, tracked for deletion.</summary>
    public string NewFilePath(string? suffix = null)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_createdFiles.Count == 0)
            {
                System.IO.Directory.CreateDirectory(Directory);
                RemoveStaleFiles();
            }

            var path = Path.Combine(Directory, $"{FilePrefix}{Guid.NewGuid():N}{suffix}{FileExtension}");
            _createdFiles.Add(path);
            return path;
        }
    }

    /// <summary>Deletes a file created by this session.</summary>
    public void DeleteFile(string path)
    {
        lock (_gate)
        {
            if (!_createdFiles.Remove(path))
            {
                throw new InvalidOperationException("Only files created by this session can be deleted.");
            }
        }

        TryDelete(path);
    }

    /// <summary>Reads sample blocks of the data file and compares them with the pattern (untimed validation).</summary>
    public KernelValidation VerifyDataFile(StorageDataFile file, int samples, int blockSize, ulong seed)
    {
        ArgumentNullException.ThrowIfNull(file);
        using var buffer = new NativeBuffer(blockSize);
        var span = new Span<byte>(buffer.Pointer, blockSize);
        var random = new DeterministicRandom(seed);
        var blocks = file.Length / blockSize;
        for (var i = 0; i < samples; i++)
        {
            var offset = random.NextInt((int)Math.Min(int.MaxValue, blocks)) * (long)blockSize;
            var read = RandomAccess.Read(file.Handle, span, offset);
            if (read != blockSize || !span.SequenceEqual(new ReadOnlySpan<byte>(PatternAt(offset), blockSize)))
            {
                return KernelValidation.Failed(string.Create(CultureInfo.InvariantCulture, $"Data read back at offset {offset} does not match what was written."));
            }
        }

        return KernelValidation.Passed;
    }

    public void Dispose()
    {
        List<string> files;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _dataFile?.Handle.Dispose();
            _dataFile = null;
            _pattern?.Dispose();
            _pattern = null;
            files = [.. _createdFiles];
            _createdFiles.Clear();
        }

        foreach (var path in files)
        {
            TryDelete(path);
        }

        try
        {
            if (System.IO.Directory.Exists(Directory) && !System.IO.Directory.EnumerateFileSystemEntries(Directory).Any())
            {
                System.IO.Directory.Delete(Directory, recursive: false);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Space that storage tests never use: max(512 MiB, 5 % of the volume capped at 10 GiB).</summary>
    public static long ReserveBytes(long volumeTotal) => Math.Max(512L << 20, Math.Min(10L << 30, volumeTotal / 20));

    private void FillSequential(SafeFileHandle handle, long length, CancellationToken cancellationToken)
    {
        const int Block = 4 << 20;
        var pattern = Pattern;
        for (long offset = 0; offset < length; offset += Block)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var size = (int)Math.Min(Block, length - offset);
            RandomAccess.Write(handle, new ReadOnlySpan<byte>(pattern + (offset % PatternBytes), size), offset);
        }
    }

    /// <summary>Removes files left by an interrupted earlier run (own folder, own naming pattern, not in use, older than 10 minutes).</summary>
    private void RemoveStaleFiles()
    {
        try
        {
            foreach (var path in System.IO.Directory.EnumerateFiles(Directory, $"{FilePrefix}*{FileExtension}", SearchOption.TopDirectoryOnly))
            {
                var info = new FileInfo(path);
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0 || DateTime.UtcNow - info.LastWriteTimeUtc < TimeSpan.FromMinutes(10))
                {
                    continue;
                }

                try
                {
                    using (File.OpenHandle(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    {
                    }

                    File.Delete(path);
                    _log?.Invoke($"Removed a leftover storage test file: {Path.GetFileName(path)}");
                }
                catch (IOException)
                {
                    // In use by another instance.
                }
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log?.Invoke($"Could not delete {Path.GetFileName(path)}: {ex.Message}");
        }
    }

    private static string NearestExistingDirectory(string path)
    {
        var current = new DirectoryInfo(path);
        while (current is not null && !current.Exists)
        {
            current = current.Parent;
        }

        return current?.FullName ?? Path.GetPathRoot(path) ?? path;
    }
}

/// <summary>The shared test file of a storage session.</summary>
public sealed class StorageDataFile(string path, SafeFileHandle handle, CacheBypassMode mode, long length)
{
    public string Path { get; } = path;
    public SafeFileHandle Handle { get; } = handle;
    public CacheBypassMode Mode { get; } = mode;
    public long Length { get; } = length;
    public bool BypassesCache => Mode != CacheBypassMode.None;
}
