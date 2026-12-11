using HardwareBenchmark.Engine.Gpu.Rendering;

namespace HardwareBenchmark.Engine.Gpu.Scenes;

/// <summary>
/// A deterministic animated scene. <see cref="Render"/> records the commands of one frame into the render target;
/// the content of frame n depends on n only (animation advances 1/60 s per frame), so any frame can be reproduced
/// exactly for validation.
/// </summary>
internal interface IGpuScene : IDisposable
{
    /// <summary>Compiles the programs and creates the static resources. Untimed.</summary>
    void Initialize(GpuDevice device, RenderTarget target);

    void Render(int frame);

    /// <summary>Workload details recorded with the result (instance counts, shadow map size...).</summary>
    IReadOnlyDictionary<string, string> Info { get; }

    /// <summary>Minimum fraction of pixels a correct frame covers (an almost empty frame means nothing was rendered).</summary>
    double MinimumCoverage { get; }

    /// <summary>
    /// Independent check of a captured frame against a CPU reference, when the scene has one (ray tracing).
    /// Null = no reference: the frame is only checked for determinism and coverage.
    /// </summary>
    SceneCheck? Verify(FrameCapture capture, int frame) => null;
}

/// <param name="Passed">The sampled pixels matched the reference within the tolerance.</param>
internal sealed record SceneCheck(bool Passed, string Message);
