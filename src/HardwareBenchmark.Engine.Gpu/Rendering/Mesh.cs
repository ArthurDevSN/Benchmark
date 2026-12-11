using Silk.NET.OpenGL;

namespace HardwareBenchmark.Engine.Gpu.Rendering;

/// <summary>Indexed triangle mesh: position (location 0) and normal (location 1), 24 bytes per vertex.</summary>
internal sealed class Mesh : IDisposable
{
    private readonly GL _gl;
    private readonly uint _vertexBuffer;
    private readonly uint _indexBuffer;

    private Mesh(GL gl, uint vertexArray, uint vertexBuffer, uint indexBuffer, uint indexCount)
    {
        _gl = gl;
        VertexArray = vertexArray;
        _vertexBuffer = vertexBuffer;
        _indexBuffer = indexBuffer;
        IndexCount = indexCount;
    }

    public uint VertexArray { get; }
    public uint IndexCount { get; }
    public uint TriangleCount => IndexCount / 3;

    public static unsafe Mesh Create(GL gl, ReadOnlySpan<float> vertices, ReadOnlySpan<uint> indices)
    {
        var vertexArray = gl.GenVertexArray();
        gl.BindVertexArray(vertexArray);
        var vertexBuffer = gl.GenBuffer();
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, vertexBuffer);
        gl.BufferData(BufferTargetARB.ArrayBuffer, vertices, BufferUsageARB.StaticDraw);
        var indexBuffer = gl.GenBuffer();
        gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, indexBuffer);
        gl.BufferData(BufferTargetARB.ElementArrayBuffer, indices, BufferUsageARB.StaticDraw);
        gl.EnableVertexAttribArray(0);
        gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 24, (void*)0);
        gl.EnableVertexAttribArray(1);
        gl.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, 24, (void*)12);
        gl.BindVertexArray(0);
        return new Mesh(gl, vertexArray, vertexBuffer, indexBuffer, (uint)indices.Length);
    }

    public unsafe void Draw(uint instances = 1)
    {
        _gl.BindVertexArray(VertexArray);
        _gl.DrawElementsInstanced(PrimitiveType.Triangles, IndexCount, DrawElementsType.UnsignedInt, null, instances);
    }

    public void Dispose()
    {
        _gl.DeleteVertexArray(VertexArray);
        _gl.DeleteBuffer(_vertexBuffer);
        _gl.DeleteBuffer(_indexBuffer);
    }

    /// <summary>UV sphere of radius 1.</summary>
    public static Mesh Sphere(GL gl, int slices, int stacks)
    {
        var vertices = new List<float>((slices + 1) * (stacks + 1) * 6);
        for (var y = 0; y <= stacks; y++)
        {
            var phi = MathF.PI * y / stacks;
            for (var x = 0; x <= slices; x++)
            {
                var theta = 2 * MathF.PI * x / slices;
                var nx = MathF.Sin(phi) * MathF.Cos(theta);
                var ny = MathF.Cos(phi);
                var nz = MathF.Sin(phi) * MathF.Sin(theta);
                vertices.AddRange([nx, ny, nz, nx, ny, nz]);
            }
        }

        return Create(gl, vertices.ToArray(), GridIndices(slices, stacks));
    }

    /// <summary>Torus in the XZ plane (major radius <paramref name="major"/>, tube radius <paramref name="minor"/>).</summary>
    public static Mesh Torus(GL gl, float major, float minor, int segments, int sides)
    {
        var vertices = new List<float>((segments + 1) * (sides + 1) * 6);
        for (var s = 0; s <= sides; s++)
        {
            // Negative angle: counter-clockwise triangles seen from outside, like the sphere.
            var v = -2 * MathF.PI * s / sides;
            for (var i = 0; i <= segments; i++)
            {
                var u = 2 * MathF.PI * i / segments;
                var nx = MathF.Cos(v) * MathF.Cos(u);
                var ny = MathF.Sin(v);
                var nz = MathF.Cos(v) * MathF.Sin(u);
                var px = (major + (minor * MathF.Cos(v))) * MathF.Cos(u);
                var pz = (major + (minor * MathF.Cos(v))) * MathF.Sin(u);
                vertices.AddRange([px, minor * ny, pz, nx, ny, nz]);
            }
        }

        return Create(gl, vertices.ToArray(), GridIndices(segments, sides));
    }

    /// <summary>Horizontal square centred on the origin at y = 0, facing up.</summary>
    public static Mesh Plane(GL gl, float halfSize) =>
        Create(
            gl,
            [-halfSize, 0, -halfSize, 0, 1, 0, halfSize, 0, -halfSize, 0, 1, 0, halfSize, 0, halfSize, 0, 1, 0, -halfSize, 0, halfSize, 0, 1, 0],
            [0, 2, 1, 0, 3, 2]);

    private static uint[] GridIndices(int columns, int rows)
    {
        var indices = new uint[columns * rows * 6];
        var k = 0;
        var stride = (uint)(columns + 1);
        for (var y = 0; y < rows; y++)
        {
            for (var x = 0; x < columns; x++)
            {
                var a = ((uint)y * stride) + (uint)x;
                var b = a + stride;

                // Counter-clockwise seen from outside.
                indices[k++] = a;
                indices[k++] = a + 1;
                indices[k++] = b;
                indices[k++] = a + 1;
                indices[k++] = b + 1;
                indices[k++] = b;
            }
        }

        return indices;
    }
}

/// <summary>Attribute-less draws: shaders derive the vertex from gl_VertexID (full-screen triangle, instanced quads).</summary>
internal sealed class EmptyVertexArray : IDisposable
{
    private readonly GL _gl;

    public EmptyVertexArray(GL gl)
    {
        _gl = gl;
        Handle = gl.GenVertexArray();
    }

    public uint Handle { get; }

    public void Bind() => _gl.BindVertexArray(Handle);

    public void Dispose() => _gl.DeleteVertexArray(Handle);
}
