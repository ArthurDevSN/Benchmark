using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.Engine.Gpu.Rendering;
using Silk.NET.OpenGL;

namespace HardwareBenchmark.Engine.Gpu.Compute;

/// <summary>
/// Device memory bandwidth: a compute shader copies one buffer into another (16-byte loads and stores). Bandwidth
/// counts the bytes read plus the bytes written. The buffers (256 MiB each, 64 MiB on mobile devices) are larger than
/// the caches of current GPUs. Validation: sampled windows of the destination must hold the source pattern.
/// </summary>
internal sealed class CopyBandwidthWorkload : IGpuComputeWorkload
{
    private const int GroupSize = 128;
    private const uint MaxGroups = 65_535;
    private const uint SourceSeed = 0x9E3779B9;
    private const uint ResetSeed = 0x7F4A7C15;
    private const int WindowBytes = 1 << 20;

    private readonly long _bytes;
    private readonly Dictionary<string, string> _info;
    private GL _gl = null!;
    private GpuDevice _device = null!;
    private ShaderProgram? _copy;
    private ShaderProgram? _fill;
    private uint _source;
    private uint _destination;
    private long _chunk;

    public CopyBandwidthWorkload(bool mobile)
    {
        _bytes = mobile ? 64L << 20 : 256L << 20;
        var mib = (_bytes >> 20).ToString(CultureInfo.InvariantCulture);
        _info = new Dictionary<string, string>
        {
            ["bufferBytes"] = _bytes.ToString(CultureInfo.InvariantCulture),
            ["accessSize"] = "16 bytes (uvec4)",
            ["counted"] = "bytes read + bytes written",
            ["validation"] = "4 windows of the destination compared with the source pattern",
        };
        Parameters = new Dictionary<string, string> { ["bufferMiB"] = mib };
    }

    public IReadOnlyDictionary<string, string> Info => _info;
    public IReadOnlyDictionary<string, string> Parameters { get; }
    public double WorkPerStep => 2.0 * _bytes;
    public double UnitDivisor => 1e9;

    public void Initialize(GpuDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        _device = device;
        _gl = device.Gl;

        // Bind in chunks no larger than GL_MAX_SHADER_STORAGE_BLOCK_SIZE (a power of two, at least 16 MiB by the spec).
        _chunk = 1L << 20;
        while (_chunk * 2 <= Math.Min(device.Info.MaxShaderStorageBlockSize, _bytes))
        {
            _chunk *= 2;
        }

        _info["chunkBytes"] = _chunk.ToString(CultureInfo.InvariantCulture);
        _copy = ShaderProgram.Create(device, ShaderLevel.Compute, (ShaderType.ComputeShader, "copy.comp.glsl"));
        _fill = ShaderProgram.Create(device, ShaderLevel.Compute, (ShaderType.ComputeShader, "fill.comp.glsl"));
        _source = GpuBuffers.Create(_gl, _bytes, BufferUsageARB.DynamicCopy);
        _destination = GpuBuffers.Create(_gl, _bytes, BufferUsageARB.DynamicCopy);
        device.CheckError($"Allocating two {_bytes >> 20} MiB buffers");
        Fill(_source, SourceSeed);
        Reset();
    }

    /// <summary>Overwrites the destination with a different pattern, so a copy that did not happen is detected.</summary>
    public void Reset() => Fill(_destination, ResetSeed);

    public void Step()
    {
        _copy!.Use();
        for (long offset = 0; offset < _bytes; offset += _chunk)
        {
            var size = Math.Min(_chunk, _bytes - offset);
            _gl.BindBufferRange(BufferTargetARB.ShaderStorageBuffer, 0, _source, (nint)offset, (nuint)size);
            _gl.BindBufferRange(BufferTargetARB.ShaderStorageBuffer, 1, _destination, (nint)offset, (nuint)size);
            var elements = (uint)(size / 16);
            _copy.Set("uCount", elements);
            _gl.DispatchCompute(Groups(elements), 1, 1);
        }

        _gl.MemoryBarrier(MemoryBarrierMask.ShaderStorageBarrierBit | MemoryBarrierMask.BufferUpdateBarrierBit);
    }

    public ComputeCheck Validate()
    {
        var window = (int)Math.Min(WindowBytes, _bytes / 4);
        long[] offsets = [0, (_bytes / 3) & ~15L, (2 * _bytes / 3) & ~15L, _bytes - window];
        var data = new byte[window];
        var mismatches = 0L;
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var offset in offsets)
        {
            GpuBuffers.Read(_gl, _destination, offset, data);
            sha.AppendData(data);
            var words = MemoryMarshal.Cast<byte, uint>(data);
            var first = (uint)(offset / 4);
            for (var i = 0; i < words.Length; i++)
            {
                if (words[i] != GpuBuffers.Hash(first + (uint)i + SourceSeed))
                {
                    mismatches++;
                }
            }
        }

        _device.CheckError("Reading the copy back");
        var checkedWords = offsets.Length * (window / 4);
        var hash = Convert.ToHexString(sha.GetHashAndReset())[..16].ToLowerInvariant();
        return mismatches == 0
            ? new ComputeCheck(ValidationStatus.Passed, string.Create(CultureInfo.InvariantCulture, $"{checkedWords} sampled words of the destination match the source pattern."), hash)
            : new ComputeCheck(ValidationStatus.Failed, string.Create(CultureInfo.InvariantCulture, $"{mismatches} of {checkedWords} sampled words of the destination are wrong."), hash);
    }

    public IReadOnlyList<SecondaryMetric> ExtraMetrics(double primaryValue, CancellationToken cancellationToken) => [];

    public void Dispose()
    {
        _copy?.Dispose();
        _fill?.Dispose();
        if (_source != 0)
        {
            _gl.DeleteBuffer(_source);
        }

        if (_destination != 0)
        {
            _gl.DeleteBuffer(_destination);
        }
    }

    private void Fill(uint buffer, uint seed)
    {
        _fill!.Use();
        _fill.Set("uSeed", seed);
        for (long offset = 0; offset < _bytes; offset += _chunk)
        {
            var size = Math.Min(_chunk, _bytes - offset);
            _gl.BindBufferRange(BufferTargetARB.ShaderStorageBuffer, 0, buffer, (nint)offset, (nuint)size);
            var elements = (uint)(size / 16);
            _fill.Set("uCount", elements);
            _fill.Set("uFirstWord", (uint)(offset / 4));
            _gl.DispatchCompute(Groups(elements), 1, 1);
        }

        _gl.MemoryBarrier(MemoryBarrierMask.ShaderStorageBarrierBit | MemoryBarrierMask.BufferUpdateBarrierBit);
    }

    private static uint Groups(uint elements) => Math.Min(MaxGroups, (elements + GroupSize - 1) / GroupSize);
}
