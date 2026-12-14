package io.github.hardwarebenchmark.java.gpu;

import android.opengl.GLES20;
import android.opengl.GLES30;

import java.util.LinkedHashMap;
import java.util.Map;

import io.github.hardwarebenchmark.java.core.Fmt;

/**
 * 3D: a grid of instanced spheres and tori on a floor, lit by a sun and many coloured point lights (Blinn-Phong,
 * per-pixel). Optional passes: a directional shadow map filtered with percentage-closer filtering, and planar
 * reflections (the field is rendered mirrored into a texture that the floor samples with ripples and a Fresnel term).
 */
final class ObjectFieldScene implements GpuScene {
    /** Which optional passes the scene renders. */
    enum Features {
        LIGHTING,
        SHADOWS,
        REFLECTIONS
    }

    private static final float SPACING = 2f;
    private static final int MAX_LIGHTS = 32;

    private final Features features;
    private final Settings settings;
    private final float[] lightPositions;
    private final float[] lightColors;
    private final Map<String, String> info = new LinkedHashMap<>();
    private final float[] view = new float[16];
    private final float[] projection = new float[16];
    private final float[] viewProjection = new float[16];
    private final float[] lightView = new float[16];
    private final float[] lightProjection = new float[16];
    private final float[] lightViewProjection = new float[16];
    private RenderTarget target;
    private ShaderProgram objects;
    private ShaderProgram floor;
    private ShaderProgram depth;
    private Mesh sphere;
    private Mesh torus;
    private Mesh plane;
    private RenderTarget reflection;
    private int shadowFramebuffer;
    private int shadowMap;

    ObjectFieldScene(GpuQualityPreset preset, Features features) {
        this.features = features;
        settings = Settings.of(preset);
        lightPositions = new float[settings.lights * 4];
        lightColors = new float[settings.lights * 4];
        info.put("objects", Integer.toString(settings.grid * settings.grid));
        info.put("pointLights", Integer.toString(settings.lights));
        info.put("sphere", settings.sphereSlices + "x" + settings.sphereStacks + " segments");
        info.put("torus", settings.torusSegments + "x" + settings.torusSides + " segments");
        info.put("shading", "per-pixel Blinn-Phong, sun + point lights, exponential fog");
        if (features == Features.SHADOWS) {
            int taps = 2 * settings.pcfRadius + 1;
            info.put("shadowMap", settings.shadowMapSize + "x" + settings.shadowMapSize + " depth, PCF " + taps + "x" + taps
                    + " (hardware 2x2 compare per tap)");
        }
        if (features == Features.REFLECTIONS) {
            info.put("reflection", "planar, " + Fmt.percent(settings.reflectionScale, 0) + " of the frame resolution, "
                    + settings.reflectionTaps + " taps");
        }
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
        objects = ShaderProgram.create(ShaderSources.Level.BASE,
                ShaderProgram.stage(GLES20.GL_VERTEX_SHADER, "objects.vert.glsl"),
                ShaderProgram.stage(GLES20.GL_FRAGMENT_SHADER, "lighting.glsl+objects.frag.glsl"));
        floor = ShaderProgram.create(ShaderSources.Level.BASE,
                ShaderProgram.stage(GLES20.GL_VERTEX_SHADER, "floor.vert.glsl"),
                ShaderProgram.stage(GLES20.GL_FRAGMENT_SHADER, "lighting.glsl+floor.frag.glsl"));
        for (ShaderProgram program : new ShaderProgram[] {objects, floor}) {
            // Distinct texture units: a sampler2D and a sampler2DShadow may never share one.
            program.use();
            program.set("uShadowMap", 1);
            program.set("uReflection", 2);
        }

        sphere = Mesh.sphere(settings.sphereSlices, settings.sphereStacks);
        torus = Mesh.torus(1f, 0.38f, settings.torusSegments, settings.torusSides);
        plane = Mesh.plane(halfExtent() * 1.8f);
        int count = settings.grid * settings.grid;
        long triangles = (count + 1) / 2 * (long) sphere.triangleCount() + count / 2 * (long) torus.triangleCount() + 2;
        info.put("trianglesPerPass", Long.toString(triangles));

        if (features == Features.SHADOWS) {
            depth = ShaderProgram.create(ShaderSources.Level.BASE,
                    ShaderProgram.stage(GLES20.GL_VERTEX_SHADER, "objects.vert.glsl"),
                    ShaderProgram.stage(GLES20.GL_FRAGMENT_SHADER, "depth.frag.glsl"));
            createShadowMap(device);
        }

        if (features == Features.REFLECTIONS) {
            int width = Math.max(1, (int) (target.width * settings.reflectionScale));
            int height = Math.max(1, (int) (target.height * settings.reflectionScale));
            reflection = RenderTarget.create(device, width, height, true);
        }

        device.checkError("Preparing the 3D scene");
    }

    private float halfExtent() {
        return settings.grid * SPACING / 2f;
    }

    @Override
    public void render(int frame) {
        float time = GpuMath.time(frame);
        float half = halfExtent();
        float angle = 0.6f + time * 0.1f;
        float eyeX = (float) Math.cos(angle) * half * 1.45f;
        float eyeY = half * 0.55f;
        float eyeZ = (float) Math.sin(angle) * half * 1.45f;
        GpuMath.lookAt(view, eyeX, eyeY, eyeZ, 0, SPACING * 0.4f, 0, 0, 1, 0);
        GpuMath.perspective(projection, GpuMath.PI / 3f, target.width / (float) target.height, 0.1f, half * 6f);
        GpuMath.multiply(viewProjection, view, projection);
        float sunAngle = 0.4f + time * 0.05f;
        float[] sun = GpuMath.normalize((float) Math.cos(sunAngle) * 0.6f, 0.75f, (float) Math.sin(sunAngle) * 0.6f);
        GpuMath.lookAt(lightView, sun[0] * half * 3f, sun[1] * half * 3f, sun[2] * half * 3f, 0, 0, 0, 0, 1, 0);
        float lightExtent = half * 1.3f;
        GpuMath.orthographic(lightProjection, -lightExtent, lightExtent, -lightExtent, lightExtent, 0.1f, half * 6f);
        GpuMath.multiply(lightViewProjection, lightView, lightProjection);
        updateLights(time, half);

        GLES20.glEnable(GLES20.GL_DEPTH_TEST);
        GLES20.glDepthFunc(GLES20.GL_LESS);
        GLES20.glEnable(GLES20.GL_CULL_FACE);
        GLES20.glCullFace(GLES20.GL_BACK);
        GLES20.glDisable(GLES20.GL_BLEND);
        boolean shadows = features == Features.SHADOWS;
        if (shadows) {
            GLES20.glBindFramebuffer(GLES20.GL_FRAMEBUFFER, shadowFramebuffer);
            GLES20.glViewport(0, 0, settings.shadowMapSize, settings.shadowMapSize);
            GLES20.glClear(GLES20.GL_DEPTH_BUFFER_BIT);
            GLES20.glEnable(GLES20.GL_POLYGON_OFFSET_FILL);
            GLES20.glPolygonOffset(2f, 4f);
            depth.use();
            setTransform(depth, lightViewProjection, lightViewProjection, time, 1f);
            drawObjects(depth);
            GLES20.glDisable(GLES20.GL_POLYGON_OFFSET_FILL);
        }

        float fogR = 0.55f;
        float fogG = 0.62f;
        float fogB = 0.72f;
        if (reflection != null) {
            // Mirrored pass: the reflection flips the winding, so front faces become clockwise. No shadows (cheaper, as in games).
            reflection.bind();
            GLES20.glClearColor(fogR, fogG, fogB, 1f);
            GLES20.glClear(GLES20.GL_COLOR_BUFFER_BIT | GLES20.GL_DEPTH_BUFFER_BIT);
            GLES20.glFrontFace(GLES20.GL_CW);
            objects.use();
            setTransform(objects, viewProjection, lightViewProjection, time, -1f);
            setLighting(objects, eyeX, eyeY, eyeZ, sun, fogR, fogG, fogB, false);
            drawObjects(objects);
            GLES20.glFrontFace(GLES20.GL_CCW);
        }

        target.bind();
        GLES20.glClearColor(fogR, fogG, fogB, 1f);
        GLES20.glClear(GLES20.GL_COLOR_BUFFER_BIT | GLES20.GL_DEPTH_BUFFER_BIT);
        if (shadows) {
            GLES20.glActiveTexture(GLES20.GL_TEXTURE1);
            GLES20.glBindTexture(GLES20.GL_TEXTURE_2D, shadowMap);
        }

        objects.use();
        setTransform(objects, viewProjection, lightViewProjection, time, 1f);
        setLighting(objects, eyeX, eyeY, eyeZ, sun, fogR, fogG, fogB, shadows);
        drawObjects(objects);

        floor.use();
        floor.setMatrix("uViewProj", viewProjection);
        floor.setMatrix("uLightViewProj", lightViewProjection);
        setLighting(floor, eyeX, eyeY, eyeZ, sun, fogR, fogG, fogB, shadows);
        floor.set("uTime", time);
        floor.set("uReflections", reflection == null ? 0 : 1);
        if (reflection != null) {
            GLES20.glActiveTexture(GLES20.GL_TEXTURE2);
            GLES20.glBindTexture(GLES20.GL_TEXTURE_2D, reflection.colorTexture);
            floor.set("uViewport", (float) target.width, (float) target.height);
            floor.set("uReflectionTaps", settings.reflectionTaps);
        }

        plane.draw(1);
        GLES20.glActiveTexture(GLES20.GL_TEXTURE0);
    }

    @Override
    public void close() {
        for (AutoCloseable resource : new AutoCloseable[] {objects, floor, depth, sphere, torus, plane, reflection}) {
            if (resource != null) {
                try {
                    resource.close();
                } catch (Exception ignored) {
                    // GL deletions do not fail.
                }
            }
        }
        if (shadowFramebuffer != 0) {
            GLES20.glDeleteFramebuffers(1, new int[] {shadowFramebuffer}, 0);
            GLES20.glDeleteTextures(1, new int[] {shadowMap}, 0);
        }
    }

    private void createShadowMap(GpuDevice device) {
        int size = settings.shadowMapSize;
        if (size > device.info.maxTextureSize) {
            throw new GpuWorkloadException("A " + size + "×" + size + " shadow map exceeds the largest texture of this driver ("
                    + device.info.maxTextureSize + ").");
        }

        int[] name = new int[1];
        GLES20.glGenTextures(1, name, 0);
        shadowMap = name[0];
        GLES20.glBindTexture(GLES20.GL_TEXTURE_2D, shadowMap);
        GLES20.glTexImage2D(GLES20.GL_TEXTURE_2D, 0, GLES30.GL_DEPTH_COMPONENT24, size, size, 0, GLES20.GL_DEPTH_COMPONENT,
                GLES20.GL_UNSIGNED_INT, null);
        GLES20.glTexParameteri(GLES20.GL_TEXTURE_2D, GLES20.GL_TEXTURE_MIN_FILTER, GLES20.GL_LINEAR);
        GLES20.glTexParameteri(GLES20.GL_TEXTURE_2D, GLES20.GL_TEXTURE_MAG_FILTER, GLES20.GL_LINEAR);
        GLES20.glTexParameteri(GLES20.GL_TEXTURE_2D, GLES20.GL_TEXTURE_WRAP_S, GLES20.GL_CLAMP_TO_EDGE);
        GLES20.glTexParameteri(GLES20.GL_TEXTURE_2D, GLES20.GL_TEXTURE_WRAP_T, GLES20.GL_CLAMP_TO_EDGE);
        GLES20.glTexParameteri(GLES20.GL_TEXTURE_2D, GLES30.GL_TEXTURE_COMPARE_MODE, GLES30.GL_COMPARE_REF_TO_TEXTURE);
        GLES20.glTexParameteri(GLES20.GL_TEXTURE_2D, GLES30.GL_TEXTURE_COMPARE_FUNC, GLES20.GL_LEQUAL);
        GLES20.glBindTexture(GLES20.GL_TEXTURE_2D, 0);

        GLES20.glGenFramebuffers(1, name, 0);
        shadowFramebuffer = name[0];
        GLES20.glBindFramebuffer(GLES20.GL_FRAMEBUFFER, shadowFramebuffer);
        GLES20.glFramebufferTexture2D(GLES20.GL_FRAMEBUFFER, GLES20.GL_DEPTH_ATTACHMENT, GLES20.GL_TEXTURE_2D, shadowMap, 0);
        GLES30.glDrawBuffers(1, new int[] {GLES20.GL_NONE}, 0);
        GLES30.glReadBuffer(GLES20.GL_NONE);
        device.checkError("Allocating the shadow map");
        int status = GLES20.glCheckFramebufferStatus(GLES20.GL_FRAMEBUFFER);
        if (status != GLES20.GL_FRAMEBUFFER_COMPLETE) {
            throw new GpuWorkloadException("The shadow map framebuffer is incomplete (" + GlNames.of(status) + ").");
        }
    }

    private void setTransform(ShaderProgram program, float[] viewProjectionMatrix, float[] lightMatrix, float time, float mirror) {
        program.setMatrix("uViewProj", viewProjectionMatrix);
        program.setMatrix("uLightViewProj", lightMatrix);
        program.set("uTime", time);
        program.set("uGrid", settings.grid);
        program.set("uSpacing", SPACING);
        program.set("uMirror", mirror);
    }

    private void setLighting(ShaderProgram program, float eyeX, float eyeY, float eyeZ, float[] sun, float fogR, float fogG,
            float fogB, boolean shadows) {
        program.set("uCameraPos", eyeX, eyeY, eyeZ);
        program.set3("uSunDirection", sun);
        program.set("uSunColor", 1.05f, 1f, 0.9f);
        program.set("uLightCount", settings.lights);
        program.setVec4Array("uLightPos", lightPositions, settings.lights);
        program.setVec4Array("uLightColor", lightColors, settings.lights);
        program.set("uShadows", shadows ? 1 : 0);
        program.set("uPcfRadius", settings.pcfRadius);
        program.set("uShadowTexel", 1f / settings.shadowMapSize);
        program.set("uFogColor", fogR, fogG, fogB);
        program.set("uFogDensity", 0.35f / halfExtent());
    }

    private void drawObjects(ShaderProgram program) {
        int count = settings.grid * settings.grid;
        int spheres = (count + 1) / 2;
        program.set("uInstanceOffset", 0);
        sphere.draw(spheres);
        program.set("uInstanceOffset", spheres);
        torus.draw(count - spheres);
    }

    private void updateLights(float time, float half) {
        for (int i = 0; i < settings.lights; i++) {
            float radius = half * (0.15f + 0.8f * fraction(i * 0.618034f));
            float speed = (0.25f + 0.35f * fraction(i * 0.77f)) * (i % 2 == 0 ? 1 : -1);
            float phase = i * 2.3999632f;
            float height = SPACING * (0.9f + 0.9f * fraction(i * 0.33f));
            lightPositions[i * 4] = (float) Math.cos(phase + time * speed) * radius;
            lightPositions[i * 4 + 1] = height;
            lightPositions[i * 4 + 2] = (float) Math.sin(phase + time * speed) * radius;
            lightPositions[i * 4 + 3] = SPACING * 5f;
            float t = fraction(i * 0.381966f);
            lightColors[i * 4] = 0.55f + 0.45f * (float) Math.cos(6.2831853f * t);
            lightColors[i * 4 + 1] = 0.55f + 0.45f * (float) Math.cos(6.2831853f * (t + 0.33f));
            lightColors[i * 4 + 2] = 0.55f + 0.45f * (float) Math.cos(6.2831853f * (t + 0.67f));
            lightColors[i * 4 + 3] = 7f;
        }
    }

    private static float fraction(float x) {
        return x - (float) Math.floor(x);
    }

    private static final class Settings {
        final int grid;
        final int lights;
        final int sphereSlices;
        final int sphereStacks;
        final int torusSegments;
        final int torusSides;
        final int shadowMapSize;
        final int pcfRadius;
        final float reflectionScale;
        final int reflectionTaps;

        private Settings(int grid, int lights, int sphereSlices, int sphereStacks, int torusSegments, int torusSides,
                int shadowMapSize, int pcfRadius, float reflectionScale, int reflectionTaps) {
            this.grid = grid;
            this.lights = lights;
            this.sphereSlices = sphereSlices;
            this.sphereStacks = sphereStacks;
            this.torusSegments = torusSegments;
            this.torusSides = torusSides;
            this.shadowMapSize = shadowMapSize;
            this.pcfRadius = pcfRadius;
            this.reflectionScale = reflectionScale;
            this.reflectionTaps = reflectionTaps;
        }

        static Settings of(GpuQualityPreset preset) {
            switch (preset) {
                case Low: return new Settings(12, 4, 24, 16, 24, 10, 1024, 0, 0.5f, 2);
                case Medium: return new Settings(16, 8, 32, 20, 32, 12, 2048, 1, 0.5f, 4);
                case High: return new Settings(24, 16, 40, 24, 48, 16, 2048, 2, 1f, 6);
                case Ultra: return new Settings(32, 24, 48, 32, 64, 20, 4096, 2, 1f, 8);
                default: return new Settings(48, MAX_LIGHTS, 64, 40, 80, 24, 4096, 3, 1f, 12);
            }
        }
    }
}
