package io.github.hardwarebenchmark.java.gpu;

import android.opengl.GLES20;
import android.opengl.GLES30;

import java.util.LinkedHashMap;
import java.util.Map;

/**
 * Particles: hundreds of thousands of camera-facing quads from 16 fountains, animated analytically in the vertex
 * shader and composited with additive blending. Bound by vertex throughput, overdraw and blending.
 */
final class ParticleScene implements GpuScene {
    private static final int EMITTERS = 16;

    private final int count;
    private final Map<String, String> info = new LinkedHashMap<>();
    private final float[] view = new float[16];
    private final float[] projection = new float[16];
    private final float[] viewProjection = new float[16];
    private RenderTarget target;
    private ShaderProgram program;
    private EmptyVertexArray vertexArray;

    ParticleScene(GpuQualityPreset preset) {
        switch (preset) {
            case Low: count = 50_000; break;
            case Medium: count = 100_000; break;
            case High: count = 200_000; break;
            case Ultra: count = 400_000; break;
            default: count = 800_000; break;
        }
        info.put("particles", Integer.toString(count));
        info.put("emitters", Integer.toString(EMITTERS));
        info.put("blending", "additive (ONE, ONE), no depth test");
    }

    @Override
    public Map<String, String> info() {
        return info;
    }

    @Override
    public double minimumCoverage() {
        return 0.05;
    }

    @Override
    public void initialize(GpuDevice device, RenderTarget target) {
        this.target = target;
        program = ShaderProgram.create(ShaderSources.Level.BASE,
                ShaderProgram.stage(GLES20.GL_VERTEX_SHADER, "particles.vert.glsl"),
                ShaderProgram.stage(GLES20.GL_FRAGMENT_SHADER, "particles.frag.glsl"));
        vertexArray = new EmptyVertexArray();
    }

    @Override
    public void render(int frame) {
        float time = GpuMath.time(frame);
        float angle = time * 0.12f;
        float eyeX = (float) Math.cos(angle) * 20f;
        float eyeZ = (float) Math.sin(angle) * 20f;
        GpuMath.lookAt(view, eyeX, 7f, eyeZ, 0, 4f, 0, 0, 1, 0);
        GpuMath.perspective(projection, GpuMath.PI / 3f, target.width / (float) target.height, 0.1f, 100f);
        GpuMath.multiply(viewProjection, view, projection);

        target.bind();
        GLES20.glDisable(GLES20.GL_DEPTH_TEST);
        GLES20.glDisable(GLES20.GL_CULL_FACE);
        GLES20.glEnable(GLES20.GL_BLEND);
        GLES20.glBlendFunc(GLES20.GL_ONE, GLES20.GL_ONE);
        GLES20.glClearColor(0.02f, 0.02f, 0.04f, 1f);
        GLES20.glClear(GLES20.GL_COLOR_BUFFER_BIT);
        program.use();
        program.setMatrix("uViewProj", viewProjection);

        // Camera axes in world space: the first two columns of the view matrix (M11 M21 M31, M12 M22 M32).
        program.set("uCameraRight", view[0], view[4], view[8]);
        program.set("uCameraUp", view[1], view[5], view[9]);
        program.set("uTime", time);
        program.set("uEmitters", EMITTERS);
        vertexArray.bind();
        GLES30.glDrawArraysInstanced(GLES20.GL_TRIANGLE_STRIP, 0, 4, count);
        GLES20.glDisable(GLES20.GL_BLEND);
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
