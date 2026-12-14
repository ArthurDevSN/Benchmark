package io.github.hardwarebenchmark.java.gpu;

import android.opengl.GLES20;

import java.util.LinkedHashMap;
import java.util.Map;

import io.github.hardwarebenchmark.java.core.Fmt;

/**
 * Ray tracing in a fragment shader: analytic spheres over a checkered plane, hard sun shadows and mirror bounces, with
 * fixed super-sampling at the highest presets. Pure arithmetic load (no textures, no geometry). This is shader ray
 * tracing on the programmable pipeline, not hardware-accelerated ray tracing.
 * <p>The same algorithm is implemented on the CPU ({@link Reference}) to verify sampled pixels of the validation
 * frame: a wrong result from the GPU's arithmetic fails the test.
 */
final class RayTraceScene implements GpuScene {
    private static final int MAX_SPHERES = 32;
    private static final float TAN_HALF_FOV = 0.57735026f; // tan(30°)
    private static final int MAX_CHANNEL_DIFFERENCE = 4;
    private static final double REQUIRED_MATCH_FRACTION = 0.97;

    private final Settings settings;
    private final Reference frameState;
    private final Map<String, String> info = new LinkedHashMap<>();
    private RenderTarget target;
    private ShaderProgram program;
    private EmptyVertexArray vertexArray;

    RayTraceScene(GpuQualityPreset preset) {
        settings = Settings.of(preset);
        frameState = new Reference(settings);
        info.put("spheres", Integer.toString(settings.spheres));
        info.put("bounces", Integer.toString(settings.bounces));
        info.put("samplesPerPixel", Integer.toString(settings.samples));
        info.put("method", "fragment shader ray tracing (analytic intersections); not hardware ray tracing");
        info.put("validation", "CPU reference on a grid of sampled pixels, ±" + MAX_CHANNEL_DIFFERENCE + "/255 per channel, ≥"
                + Fmt.percent(REQUIRED_MATCH_FRACTION, 0) + " must match");
    }

    @Override
    public Map<String, String> info() {
        return info;
    }

    @Override
    public double minimumCoverage() {
        return 0.5;
    }

    @Override
    public void initialize(GpuDevice device, RenderTarget target) {
        this.target = target;
        program = ShaderProgram.create(ShaderSources.Level.BASE,
                ShaderProgram.stage(GLES20.GL_VERTEX_SHADER, "fullscreen.vert.glsl"),
                ShaderProgram.stage(GLES20.GL_FRAGMENT_SHADER, "raytrace.frag.glsl"));
        vertexArray = new EmptyVertexArray();
    }

    @Override
    public void render(int frame) {
        Reference scene = frameState.update(GpuMath.time(frame), target.width, target.height);
        target.bind();
        GLES20.glDisable(GLES20.GL_DEPTH_TEST);
        GLES20.glDisable(GLES20.GL_CULL_FACE);
        GLES20.glDisable(GLES20.GL_BLEND);
        program.use();
        program.set("uResolution", (float) target.width, (float) target.height);
        program.set3("uEye", scene.eye);
        program.set3("uRight", scene.right);
        program.set3("uUp", scene.up);
        program.set3("uForward", scene.forward);
        program.set("uTanHalfFov", TAN_HALF_FOV);
        program.set("uSphereCount", settings.spheres);
        program.setVec4Array("uSpheres", scene.spheres, settings.spheres);
        program.setVec4Array("uMaterials", scene.materials, settings.spheres);
        program.set("uBounces", settings.bounces);
        program.set("uSamples", settings.samples);
        program.set3("uSun", Reference.SUN);
        vertexArray.bind();
        GLES20.glDrawArrays(GLES20.GL_TRIANGLES, 0, 3);
    }

    @Override
    public SceneCheck verify(FrameCapture capture, int frame) {
        Reference scene = new Reference(settings).update(GpuMath.time(frame), capture.width, capture.height);
        return check(scene, capture.width, capture.height, (x, y) -> capture.pixel(x, y));
    }

    /** Pixel source of {@link #check}: RGB of (x, y), y counted from the bottom row. */
    interface PixelSource {
        int[] pixel(int x, int y);
    }

    static SceneCheck check(Reference scene, int width, int height, PixelSource image) {
        final int columns = 24;
        final int rows = 16;
        int mismatches = 0;
        int worst = 0;
        for (int row = 0; row < rows; row++) {
            for (int column = 0; column < columns; column++) {
                int x = (int) ((column + 0.37) * width / columns);
                int y = (int) ((row + 0.61) * height / rows);
                int[] expected = scene.pixel(x, y);
                int[] actual = image.pixel(x, y);
                int difference = Math.max(Math.abs(actual[0] - expected[0]),
                        Math.max(Math.abs(actual[1] - expected[1]), Math.abs(actual[2] - expected[2])));
                worst = Math.max(worst, difference);
                if (difference > MAX_CHANNEL_DIFFERENCE) {
                    mismatches++;
                }
            }
        }

        int total = columns * rows;
        double matched = (total - mismatches) / (double) total;
        String message = (total - mismatches) + "/" + total + " sampled pixels match the CPU reference within ±"
                + MAX_CHANNEL_DIFFERENCE + "/255 (largest difference " + worst + ").";
        return new SceneCheck(matched >= REQUIRED_MATCH_FRACTION, message);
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

    static final class Settings {
        final int spheres;
        final int bounces;
        final int samples;

        Settings(int spheres, int bounces, int samples) {
            this.spheres = spheres;
            this.bounces = bounces;
            this.samples = samples;
        }

        static Settings of(GpuQualityPreset preset) {
            switch (preset) {
                case Low: return new Settings(8, 1, 1);
                case Medium: return new Settings(12, 2, 1);
                case High: return new Settings(16, 3, 1);
                case Ultra: return new Settings(24, 4, 2);
                default: return new Settings(MAX_SPHERES, 5, 4);
            }
        }
    }

    /**
     * The scene state of one frame (uploaded as uniforms) and a CPU implementation of raytrace.frag.glsl in single
     * precision, like the .NET reference.
     */
    static final class Reference {
        static final float[] SUN = GpuMath.normalize(0.5f, 0.8f, 0.3f);

        final Settings settings;

        /** Centre and radius of each sphere (vec4). */
        final float[] spheres;

        /** Albedo and reflectivity of each sphere (vec4). */
        final float[] materials;

        final float[] eye = new float[3];
        final float[] forward = new float[3];
        final float[] right = new float[3];
        final float[] up = new float[3];
        private int width;
        private int height;

        Reference(Settings settings) {
            this.settings = settings;
            spheres = new float[settings.spheres * 4];
            materials = new float[settings.spheres * 4];
        }

        /** Positions the spheres and the camera for time {@code time}. */
        Reference update(float time, int frameWidth, int frameHeight) {
            width = frameWidth;
            height = frameHeight;
            for (int i = 0; i < settings.spheres; i++) {
                int ring = i % 3;
                float orbit = 1.8f + 1.6f * ring;
                float direction = ring % 2 == 0 ? 1f : -1f;
                float angle = i * 2.3999632f + time * (0.3f + 0.1f * ring) * direction;
                float radius = 0.45f + 0.35f * fraction(i * 0.618034f);
                float y = radius + 0.25f * (1f + (float) Math.sin(time * 1.3f + i));
                spheres[i * 4] = (float) Math.cos(angle) * orbit;
                spheres[i * 4 + 1] = y;
                spheres[i * 4 + 2] = (float) Math.sin(angle) * orbit;
                spheres[i * 4 + 3] = radius;
                float t = fraction(i * 0.381966f);
                materials[i * 4] = 0.55f + 0.45f * (float) Math.cos(6.2831853f * t);
                materials[i * 4 + 1] = 0.55f + 0.45f * (float) Math.cos(6.2831853f * (t + 0.33f));
                materials[i * 4 + 2] = 0.55f + 0.45f * (float) Math.cos(6.2831853f * (t + 0.67f));
                materials[i * 4 + 3] = 0.15f + 0.6f * fraction(i * 0.7548776f);
            }

            float cameraAngle = time * 0.08f;
            eye[0] = (float) Math.cos(cameraAngle) * 9.5f;
            eye[1] = 3.2f;
            eye[2] = (float) Math.sin(cameraAngle) * 9.5f;
            float[] f = GpuMath.normalize(0 - eye[0], 0.8f - eye[1], 0 - eye[2]);
            System.arraycopy(f, 0, forward, 0, 3);
            float[] r = GpuMath.normalize(GpuMath.cross(forward[0], forward[1], forward[2], 0, 1, 0));
            System.arraycopy(r, 0, right, 0, 3);
            float[] u = GpuMath.cross(right[0], right[1], right[2], forward[0], forward[1], forward[2]);
            System.arraycopy(u, 0, up, 0, 3);
            return this;
        }

        /** Expected 8-bit colour of pixel (x, y), y counted from the bottom row. */
        int[] pixel(int x, int y) {
            float sumR = 0;
            float sumG = 0;
            float sumB = 0;
            float aspect = width / (float) height;
            for (int s = 0; s < settings.samples; s++) {
                float offsetX = settings.samples == 1 ? 0f : ((s & 1) - 0.5f) * 0.5f;
                float offsetY = settings.samples == 1 ? 0f : (((s >> 1) & 1) - 0.5f) * 0.5f;
                float ndcX = (x + 0.5f + offsetX) / width * 2f - 1f;
                float ndcY = (y + 0.5f + offsetY) / height * 2f - 1f;
                float sx = ndcX * aspect * TAN_HALF_FOV;
                float sy = ndcY * TAN_HALF_FOV;
                float[] rd = GpuMath.normalize(
                        forward[0] + right[0] * sx + up[0] * sy,
                        forward[1] + right[1] * sx + up[1] * sy,
                        forward[2] + right[2] * sx + up[2] * sy);
                float[] color = trace(eye[0], eye[1], eye[2], rd[0], rd[1], rd[2]);
                sumR += color[0];
                sumG += color[1];
                sumB += color[2];
            }
            float samples = settings.samples;
            return new int[] {quantize(sumR / samples), quantize(sumG / samples), quantize(sumB / samples)};
        }

        private static int quantize(float linear) {
            float encoded = (float) Math.pow(Math.max(linear, 0f), 1f / 2.2f);
            return (int) Math.rint(Math.max(0f, Math.min(1f, encoded)) * 255f);
        }

        private float[] trace(float rox, float roy, float roz, float rdx, float rdy, float rdz) {
            float cr = 0;
            float cg = 0;
            float cb = 0;
            float tr = 1;
            float tg = 1;
            float tb = 1;
            Hit hit = new Hit();
            for (int bounce = 0; bounce <= settings.bounces; bounce++) {
                if (!nearest(rox, roy, roz, rdx, rdy, rdz, hit)) {
                    float[] sky = sky(rdx, rdy, rdz);
                    cr += tr * sky[0];
                    cg += tg * sky[1];
                    cb += tb * sky[2];
                    break;
                }

                float px = rox + rdx * hit.t + hit.nx * 1e-3f;
                float py = roy + rdy * hit.t + hit.ny * 1e-3f;
                float pz = roz + rdz * hit.t + hit.nz * 1e-3f;
                float ndl = Math.max(hit.nx * SUN[0] + hit.ny * SUN[1] + hit.nz * SUN[2], 0f);
                float lit = ndl > 0f && !occluded(px, py, pz, SUN[0], SUN[1], SUN[2]) ? ndl : 0f;
                float shade = 0.12f + 0.88f * lit;
                float keep = 1f - hit.reflectivity;
                cr += tr * hit.albedoR * shade * keep;
                cg += tg * hit.albedoG * shade * keep;
                cb += tb * hit.albedoB * shade * keep;
                tr *= hit.albedoR * hit.reflectivity;
                tg *= hit.albedoG * hit.reflectivity;
                tb *= hit.albedoB * hit.reflectivity;
                rox = px;
                roy = py;
                roz = pz;
                float d = rdx * hit.nx + rdy * hit.ny + rdz * hit.nz;
                float twice = d + d;
                rdx = rdx - twice * hit.nx;
                rdy = rdy - twice * hit.ny;
                rdz = rdz - twice * hit.nz;
                if (Math.max(tr, Math.max(tg, tb)) < 0.01f) {
                    break;
                }
            }
            return new float[] {cr, cg, cb};
        }

        private static final class Hit {
            float t;
            float nx;
            float ny;
            float nz;
            float albedoR;
            float albedoG;
            float albedoB;
            float reflectivity;
        }

        private boolean nearest(float rox, float roy, float roz, float rdx, float rdy, float rdz, Hit hit) {
            float best = 1e9f;
            int index = -1;
            for (int i = 0; i < settings.spheres; i++) {
                float ocx = rox - spheres[i * 4];
                float ocy = roy - spheres[i * 4 + 1];
                float ocz = roz - spheres[i * 4 + 2];
                float b = ocx * rdx + ocy * rdy + ocz * rdz;
                float c = (ocx * ocx + ocy * ocy + ocz * ocz) - spheres[i * 4 + 3] * spheres[i * 4 + 3];
                float h = b * b - c;
                if (h > 0f) {
                    float t = -b - (float) Math.sqrt(h);
                    if (t > 1e-3f && t < best) {
                        best = t;
                        index = i;
                    }
                }
            }

            if (rdy < -1e-6f) {
                float t = -roy / rdy;
                if (t > 1e-3f && t < best) {
                    best = t;
                    index = -2;
                }
            }

            if (index == -1) {
                return false;
            }

            hit.t = best;
            float px = rox + rdx * best;
            float py = roy + rdy * best;
            float pz = roz + rdz * best;
            if (index == -2) {
                hit.nx = 0;
                hit.ny = 1;
                hit.nz = 0;
                float checker = modulo((float) Math.floor(px) + (float) Math.floor(pz), 2f);
                hit.albedoR = mix(0.25f, 0.85f, checker);
                hit.albedoG = hit.albedoR;
                hit.albedoB = hit.albedoR;
                hit.reflectivity = 0.25f;
            } else {
                float radius = spheres[index * 4 + 3];
                hit.nx = (px - spheres[index * 4]) / radius;
                hit.ny = (py - spheres[index * 4 + 1]) / radius;
                hit.nz = (pz - spheres[index * 4 + 2]) / radius;
                hit.albedoR = materials[index * 4];
                hit.albedoG = materials[index * 4 + 1];
                hit.albedoB = materials[index * 4 + 2];
                hit.reflectivity = materials[index * 4 + 3];
            }
            return true;
        }

        private boolean occluded(float rox, float roy, float roz, float rdx, float rdy, float rdz) {
            for (int i = 0; i < settings.spheres; i++) {
                float ocx = rox - spheres[i * 4];
                float ocy = roy - spheres[i * 4 + 1];
                float ocz = roz - spheres[i * 4 + 2];
                float b = ocx * rdx + ocy * rdy + ocz * rdz;
                float c = (ocx * ocx + ocy * ocy + ocz * ocz) - spheres[i * 4 + 3] * spheres[i * 4 + 3];
                float h = b * b - c;
                if (h > 0f && -b - (float) Math.sqrt(h) > 1e-3f) {
                    return true;
                }
            }
            return false;
        }

        private static float[] sky(float rdx, float rdy, float rdz) {
            float t = 0.5f * (rdy + 1f);
            float glow = 4f * (float) Math.pow(Math.max(rdx * SUN[0] + rdy * SUN[1] + rdz * SUN[2], 0f), 256f);
            return new float[] {mix(0.90f, 0.35f, t) + glow, mix(0.85f, 0.55f, t) + glow, mix(0.80f, 0.90f, t) + glow};
        }

        private static float mix(float a, float b, float t) {
            return a * (1f - t) + b * t;
        }

        // GLSL mod(): x - y * floor(x / y) (differs from the remainder operator for negative values).
        private static float modulo(float x, float y) {
            return x - y * (float) Math.floor(x / y);
        }

        private static float fraction(float x) {
            return x - (float) Math.floor(x);
        }
    }
}
