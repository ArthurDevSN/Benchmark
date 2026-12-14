package io.github.hardwarebenchmark.java.gpu;

import android.opengl.GLES20;
import android.opengl.GLES32;

import java.util.LinkedHashMap;
import java.util.Map;

/**
 * Tessellation: a terrain of quad patches subdivided by the tessellator at a fixed level and displaced by fractal
 * noise evaluated per generated vertex (normals by central differences). Exercises the tessellation stages and vertex
 * throughput. Requires OpenGL ES 3.2.
 */
final class TerrainScene implements GpuScene {
    private static final float EXTENT = 40f;
    private static final float HEIGHT = 9f;

    /**
     * Upper bound of tessellator-generated vertices per draw call: the patches are drawn in chunks of equal size (some
     * drivers handle one huge tessellated draw badly). The chunking is identical on every renderer.
     */
    private static final int MAX_VERTICES_PER_DRAW = 16_384;

    private final int patches;
    private final int level;
    private final int patchesPerDraw;
    private final Map<String, String> info = new LinkedHashMap<>();
    private final float[] view = new float[16];
    private final float[] projection = new float[16];
    private final float[] viewProjection = new float[16];
    private final float[] sunDirection = GpuMath.normalize(0.4f, 0.7f, 0.2f);
    private RenderTarget target;
    private ShaderProgram program;
    private EmptyVertexArray vertexArray;

    TerrainScene(GpuQualityPreset preset) {
        switch (preset) {
            case Low: patches = 16; level = 8; break;
            case Medium: patches = 24; level = 16; break;
            case High: patches = 32; level = 24; break;
            case Ultra: patches = 40; level = 32; break;
            default: patches = 48; level = 48; break;
        }
        long triangles = (long) patches * patches * level * level * 2;
        patchesPerDraw = Math.max(1, MAX_VERTICES_PER_DRAW / ((level + 1) * (level + 1)));
        int draws = (patches * patches + patchesPerDraw - 1) / patchesPerDraw;
        info.put("patches", patches + "x" + patches);
        info.put("tessellationLevel", Integer.toString(level));
        info.put("triangles", Long.toString(triangles));
        info.put("displacement", "5-octave value noise per vertex, normals by central differences");
        info.put("drawCalls", Integer.toString(draws));
    }

    @Override
    public Map<String, String> info() {
        return info;
    }

    @Override
    public double minimumCoverage() {
        return 0.4;
    }

    @Override
    public void initialize(GpuDevice device, RenderTarget target) {
        if (device.info.maxTessellationLevel < level) {
            throw new GpuWorkloadException("The driver supports tessellation level " + device.info.maxTessellationLevel
                    + "; this preset needs " + level + ".");
        }

        this.target = target;
        program = ShaderProgram.create(ShaderSources.Level.TESSELLATION,
                ShaderProgram.stage(GLES20.GL_VERTEX_SHADER, "terrain.vert.glsl"),
                ShaderProgram.stage(GLES32.GL_TESS_CONTROL_SHADER, "terrain.tesc.glsl"),
                ShaderProgram.stage(GLES32.GL_TESS_EVALUATION_SHADER, "terrain.tese.glsl"),
                ShaderProgram.stage(GLES20.GL_FRAGMENT_SHADER, "terrain.frag.glsl"));
        vertexArray = new EmptyVertexArray();
    }

    @Override
    public void render(int frame) {
        float time = GpuMath.time(frame);
        float angle = 0.3f + time * 0.06f;
        float eyeX = (float) Math.cos(angle) * EXTENT * 1.15f;
        float eyeY = EXTENT * 0.55f;
        float eyeZ = (float) Math.sin(angle) * EXTENT * 1.15f;
        GpuMath.lookAt(view, eyeX, eyeY, eyeZ, 0, 0, 0, 0, 1, 0);
        GpuMath.perspective(projection, GpuMath.PI / 3f, target.width / (float) target.height, 0.5f, EXTENT * 5f);
        GpuMath.multiply(viewProjection, view, projection);

        target.bind();
        GLES20.glEnable(GLES20.GL_DEPTH_TEST);
        GLES20.glDepthFunc(GLES20.GL_LESS);
        GLES20.glDisable(GLES20.GL_CULL_FACE);
        GLES20.glDisable(GLES20.GL_BLEND);
        GLES20.glClearColor(0.62f, 0.70f, 0.80f, 1f);
        GLES20.glClear(GLES20.GL_COLOR_BUFFER_BIT | GLES20.GL_DEPTH_BUFFER_BIT);
        program.use();
        program.set("uPatches", patches);
        program.set("uExtent", EXTENT);
        program.set("uLevel", (float) level);
        program.setMatrix("uViewProj", viewProjection);
        program.set("uTime", time);
        program.set("uHeight", HEIGHT);
        program.set("uCameraPos", eyeX, eyeY, eyeZ);
        program.set3("uSunDirection", sunDirection);
        GLES32.glPatchParameteri(GLES32.GL_PATCH_VERTICES, 4);
        vertexArray.bind();
        int total = patches * patches;
        for (int first = 0; first < total; first += patchesPerDraw) {
            int count = Math.min(patchesPerDraw, total - first);
            GLES20.glDrawArrays(GLES32.GL_PATCHES, first * 4, count * 4);
        }
    }

    @Override
    public void close() {
        if (program != null) {
            program.close();
        }
        if (vertexArray != null) {
            vertexArray.close();
        }
    }
}
