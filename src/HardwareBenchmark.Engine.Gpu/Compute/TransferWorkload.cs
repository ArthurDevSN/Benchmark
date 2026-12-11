using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.Engine.Gpu.Rendering;
using Silk.NET.OpenGL;

namespace HardwareBenchmark.Engine.Gpu.Compute;

/// <summary>
/// Host ↔ GPU transfers through the driver: 64 MiB uploads with glBufferSubData (alternating between two buffers so
/// that an upload never waits for the previous one), then mapped readbacks. On a discrete GPU this is bound by the bus
/// (PCIe); on integrated and software renderers by system memory. Informational: not part of the GPU scores.
/// </summary>
internal sealed class TransferWorkload : IGpuComputeWorkload
{
    private const long Bytes = 64L << 20;
    private const int ReadbackRepetitions = 5;

    private readonly uint[] _buffers = new uint[2];
    private byte[] _host = [];
    private byte[] _scratch = [];
    private GL _gl = null!;
    private int _next;
    private uint _lastWritten;

    public TransferWorkload()
    {
        Info = new Dictionary<string, string>
        {
            ["bytesPerTransfer"] = Bytes.ToString(CultureInfo.InvariantCulture),
            ["upload"] = "glBufferSubData, two buffers used alternately",
            ["readback"] = $"glMapBufferRange (read), copied to host memory, median of {ReadbackRepetitions}",
        };
        Parameters = new Dictionary<string, string> { ["bufferMiB"] = (Bytes >> 20).ToString(CultureInfo.InvariantCulture) };
    }

    public IReadOnlyDictionary<string, string> Info { get; }
    public IReadOnlyDictionary<string, string> Parameters { get; }
    public double WorkPerStep => Bytes;
    public double UnitDivisor => 1e9;

    public void Initialize(GpuDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        _gl = device.Gl;
        _host = GC.AllocateUninitializedArray<byte>((int)Bytes, pinned: true);
        _scratch = GC.AllocateUninitializedArray<byte>((int)Bytes, pinned: true);
        var words = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(_host.AsSpan());
        for (var i = 0; i < words.Length; i++)
        {
            words[i] = GpuBuffers.Hash((uint)i);
        }

        for (var i = 0; i < 2; i++)
        {
            _buffers[i] = GpuBuffers.Create(_gl, Bytes, BufferUsageARB.StreamDraw);
        }

        device.CheckError("Allocating the transfer buffers");
    }

    public void Reset() => _next = 0;

    public void Step()
    {
        _lastWritten = _buffers[_next];
        GpuBuffers.Upload(_gl, _lastWritten, 0, _host);
        _next ^= 1;
    }

    public ComputeCheck Validate()
    {
        GpuBuffers.Read(_gl, _lastWritten, 0, _scratch);
        var hash = Convert.ToHexString(SHA256.HashData(_scratch))[..16].ToLowerInvariant();
        return _scratch.AsSpan().SequenceEqual(_host)
            ? new ComputeCheck(ValidationStatus.Passed, "The uploaded 64 MiB read back unchanged.", hash)
            : new ComputeCheck(ValidationStatus.Failed, "The data read back differs from the data uploaded.", hash);
    }

    public IReadOnlyList<SecondaryMetric> ExtraMetrics(double primaryValue, CancellationToken cancellationToken)
    {
        var rates = new List<double>(ReadbackRepetitions);
        for (var i = 0; i < ReadbackRepetitions; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _gl.Finish();
            var start = Stopwatch.GetTimestamp();
            GpuBuffers.Read(_gl, _buffers[i % 2], 0, _scratch);
            rates.Add(Bytes / Stopwatch.GetElapsedTime(start).TotalSeconds / 1e9);
        }

        rates.Sort();
        return [new SecondaryMetric("readback", "GPU → host readback", rates[rates.Count / 2], "GB/s")];
    }

    public void Dispose()
    {
        foreach (var buffer in _buffers.Where(b => b != 0))
        {
            _gl.DeleteBuffer(buffer);
        }
    }
}
