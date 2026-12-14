package io.github.hardwarebenchmark.java.gpu;

import android.opengl.GLES20;
import android.opengl.GLES30;

import java.nio.Buffer;
import java.nio.ByteBuffer;
import java.util.LinkedHashMap;
import java.util.Map;

/**
 * 2D: thousands of rotating, tinted, alpha-blended sprites sampled from a mipmapped texture atlas. Bound by texture
 * sampling, blending and fill rate (sprites overlap many times).
 */
final class SpriteScene implements GpuScene {
    private static final int ATLAS_SIZE = 512;
    private static final float SPRITE_SIZE = 0.035f;

    private final int count;
    private final Map<String, String> info = new LinkedHashMap<>();
    private RenderTarget target;
    private ShaderProgram program;
    private EmptyVertexArray vertexArray;
    private int atlas;

    SpriteScene(GpuQualityPreset preset) {
        switch (preset) {
            case Low: count = 5_000; break;
            case Medium: count = 10_000; break;
            case High: count = 20_000; break;
            case Ultra: count = 40_000; break;
            default: count = 80_000; break;
        }
        info.put("sprites", Integer.toString(count));
        info.put("atlas", ATLAS_SIZE + "x" + ATLAS_SIZE + " RGBA8, mipmapped, trilinear");
        info.put("blending", "alpha (SRC_ALPHA, ONE_MINUS_SRC_ALPHA)");
    }

    @Override
    public Map<String, String> info() {
        return info;
    }

    @Override
    public double minimumCoverage() {
        return 0.2;
    }

    @Override
    public void initialize(GpuDevice device, RenderTarget target) {
        this.target = target;
        program = ShaderProgram.create(ShaderSources.Level.BASE,
                ShaderProgram.stage(GLES20.GL_VERTEX_SHADER, "sprites.vert.glsl"),
                ShaderProgram.stage(GLES20.GL_FRAGMENT_SHADER, "sprites.frag.glsl"));
        program.use();
        program.set("uAtlas", 0);
        vertexArray = new EmptyVertexArray();

        int[] name = new int[1];
        GLES20.glGenTextures(1, name, 0);
        atlas = name[0];
        GLES20.glBindTexture(GLES20.GL_TEXTURE_2D, atlas);
        byte[] pixels = createAtlas();
        ByteBuffer data = ByteBuffer.allocateDirect(pixels.length);
        data.put(pixels);
        ((Buffer) data).position(0);
        GLES20.glTexImage2D(GLES20.GL_TEXTURE_2D, 0, GLES30.GL_RGBA8, ATLAS_SIZE, ATLAS_SIZE, 0, GLES20.GL_RGBA,
                GLES20.GL_UNSIGNED_BYTE, data);
        GLES20.glGenerateMipmap(GLES20.GL_TEXTURE_2D);
        GLES20.glTexParameteri(GLES20.GL_TEXTURE_2D, GLES20.GL_TEXTURE_MIN_FILTER, GLES20.GL_LINEAR_MIPMAP_LINEAR);
        GLES20.glTexParameteri(GLES20.GL_TEXTURE_2D, GLES20.GL_TEXTURE_MAG_FILTER, GLES20.GL_LINEAR);
        GLES20.glTexParameteri(GLES20.GL_TEXTURE_2D, GLES20.GL_TEXTURE_WRAP_S, GLES20.GL_CLAMP_TO_EDGE);
        GLES20.glTexParameteri(GLES20.GL_TEXTURE_2D, GLES20.GL_TEXTURE_WRAP_T, GLES20.GL_CLAMP_TO_EDGE);
    }

    @Override
    public void render(int frame) {
        target.bind();
        GLES20.glDisable(GLES20.GL_DEPTH_TEST);
        GLES20.glDisable(GLES20.GL_CULL_FACE);
        GLES20.glEnable(GLES20.GL_BLEND);
        GLES20.glBlendFunc(GLES20.GL_SRC_ALPHA, GLES20.GL_ONE_MINUS_SRC_ALPHA);
        GLES20.glClearColor(0.05f, 0.06f, 0.08f, 1f);
        GLES20.glClear(GLES20.GL_COLOR_BUFFER_BIT);
        program.use();
        program.set("uTime", GpuMath.time(frame));
        program.set("uSize", SPRITE_SIZE);
        program.set("uAspect", target.height / (float) target.width, 1f);
        GLES20.glActiveTexture(GLES20.GL_TEXTURE0);
        GLES20.glBindTexture(GLES20.GL_TEXTURE_2D, atlas);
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
        if (atlas != 0) {
            GLES20.glDeleteTextures(1, new int[] {atlas}, 0);
        }
    }

    /** 2×2 atlas of procedural sprites (disc, ring, star, striped tile) with transparent borders. */
    static byte[] createAtlas() {
        final int cellSize = ATLAS_SIZE / 2;
        byte[] pixels = new byte[ATLAS_SIZE * ATLAS_SIZE * 4];
        for (int cell = 0; cell < 4; cell++) {
            int cx = (cell & 1) * cellSize;
            int cy = (cell >> 1) * cellSize;
            for (int y = 0; y < cellSize; y++) {
                for (int x = 0; x < cellSize; x++) {
                    float u = (x + 0.5f) / cellSize * 2 - 1;
                    float v = (y + 0.5f) / cellSize * 2 - 1;
                    float d = (float) Math.sqrt(u * u + v * v);
                    float alpha;
                    float shade;
                    switch (cell) {
                        case 0:
                            alpha = smoothStep(0.92f, 0.80f, d);
                            shade = 1f - 0.35f * d;
                            break;
                        case 1:
                            alpha = smoothStep(0.14f, 0.06f, Math.abs(d - 0.62f));
                            shade = 0.95f;
                            break;
                        case 2:
                            alpha = smoothStep(0.05f, -0.03f, d - (0.55f + 0.3f * (float) Math.cos(5 * (float) Math.atan2(v, u))));
                            shade = 1f - 0.3f * d;
                            break;
                        default:
                            alpha = smoothStep(0.9f, 0.82f, Math.max(Math.abs(u), Math.abs(v)));
                            shade = (((int) Math.floor((u + v + 2) * 4)) & 1) == 0 ? 1f : 0.65f;
                            break;
                    }
                    int offset = (((cy + y) * ATLAS_SIZE) + cx + x) * 4;
                    byte value = (byte) (int) clamp(shade * 255f, 0, 255);
                    pixels[offset] = value;
                    pixels[offset + 1] = value;
                    pixels[offset + 2] = value;
                    pixels[offset + 3] = (byte) (int) clamp(alpha * 255f, 0, 255);
                }
            }
        }
        return pixels;
    }

    private static float smoothStep(float edge0, float edge1, float x) {
        float t = clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3 - 2 * t);
    }

    private static float clamp(float value, float min, float max) {
        return Math.max(min, Math.min(max, value));
    }
}
