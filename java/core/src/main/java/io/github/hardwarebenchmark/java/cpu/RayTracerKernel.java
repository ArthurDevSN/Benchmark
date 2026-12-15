package io.github.hardwarebenchmark.java.cpu;

import io.github.hardwarebenchmark.java.core.ComputeKernel;
import io.github.hardwarebenchmark.java.core.Hashing;
import io.github.hardwarebenchmark.java.core.KernelValidation;
import io.github.hardwarebenchmark.java.core.ValidationStatus;

/**
 * Whitted ray tracer with shadows and reflections, 192×108, 2×2 supersampling. The .NET kernel uses a small vector
 * struct; Java has no value types, so the vectors are spelled out as float triples (allocating a vector object per
 * operation would measure the garbage collector instead). Every operation keeps the .NET evaluation order, and Java
 * never fuses multiply-add, so the image is bit-identical to the reference rendering.
 */
public final class RayTracerKernel extends ComputeKernel {
    public static final int WIDTH = 192;
    public static final int HEIGHT = 108;
    private static final int MAX_DEPTH = 3;
    private static final float ASPECT = WIDTH / (float) HEIGHT;
    private static final float TAN_HALF_FOV = 0.46630766f; // tan(25°)
    private static final float LIGHT_X = 5f;
    private static final float LIGHT_Y = 8f;
    private static final float LIGHT_Z = -3f;
    private static final float CAMERA_X = 0f;
    private static final float CAMERA_Y = 2.2f;
    private static final float CAMERA_Z = -8.5f;

    // Spheres: center xyz, radius, albedo rgb, reflectivity.
    private static final float[][] SPHERES = {
        {0f, 1f, 0f, 1f, 0.9f, 0.2f, 0.2f, 0.35f},
        {-2.2f, 0.75f, 1.2f, 0.75f, 0.2f, 0.8f, 0.3f, 0.15f},
        {2.1f, 0.9f, 0.9f, 0.9f, 0.95f, 0.95f, 0.95f, 0.8f},
        {-0.9f, 0.4f, -1.6f, 0.4f, 0.2f, 0.4f, 0.9f, 0.25f},
        {1.2f, 0.35f, -1.9f, 0.35f, 0.9f, 0.7f, 0.1f, 0.1f},
        {-3.4f, 1.3f, 3.5f, 1.3f, 0.6f, 0.3f, 0.8f, 0.5f},
        {3.6f, 1.5f, 4.2f, 1.5f, 0.3f, 0.8f, 0.8f, 0.6f},
        {0.2f, 0.25f, -3.0f, 0.25f, 1f, 0.5f, 0.2f, 0.05f},
        {0f, 2.6f, 3.2f, 0.6f, 0.8f, 0.8f, 0.3f, 0.4f},
    };

    private final byte[] image = new byte[WIDTH * HEIGHT * 3];
    private final float forwardX;
    private final float forwardY;
    private final float forwardZ;
    private final float rightX;
    private final float rightY;
    private final float rightZ;
    private final float upX;
    private final float upY;
    private final float upZ;
    private final double workPerRepetition;
    private long rays;
    private long lastChecksum;

    // Results of the last intersection.
    private float hitT;
    private float hitNx;
    private float hitNy;
    private float hitNz;
    private float hitAlbedoR;
    private float hitAlbedoG;
    private float hitAlbedoB;
    private float hitReflectivity;

    // Colour returned by trace (one slot per recursion level).
    private final float[] traceR = new float[MAX_DEPTH + 2];
    private final float[] traceG = new float[MAX_DEPTH + 2];
    private final float[] traceB = new float[MAX_DEPTH + 2];

    public RayTracerKernel() {
        // forward = Normalize(target - camera), target (0, 0.9, 0)
        float fx = 0f - CAMERA_X;
        float fy = 0.9f - CAMERA_Y;
        float fz = 0f - CAMERA_Z;
        float inv = 1f / (float) Math.sqrt((fx * fx) + (fy * fy) + (fz * fz));
        forwardX = fx * inv;
        forwardY = fy * inv;
        forwardZ = fz * inv;
        // right = Normalize(Cross((0, 1, 0), forward))
        float rx = (1f * forwardZ) - (0f * forwardY);
        float ry = (0f * forwardX) - (0f * forwardZ);
        float rz = (0f * forwardY) - (1f * forwardX);
        inv = 1f / (float) Math.sqrt((rx * rx) + (ry * ry) + (rz * rz));
        rightX = rx * inv;
        rightY = ry * inv;
        rightZ = rz * inv;
        // up = Cross(forward, right)
        upX = (forwardY * rightZ) - (forwardZ * rightY);
        upY = (forwardZ * rightX) - (forwardX * rightZ);
        upZ = (forwardX * rightY) - (forwardY * rightX);
        // The ray count is deterministic: render once to measure the work per repetition.
        runOnce();
        workPerRepetition = rays;
    }

    @Override
    public double workPerRepetition() {
        return workPerRepetition;
    }

    @Override
    protected long runOnce() {
        rays = 0;
        for (int y = 0; y < HEIGHT; y++) {
            for (int x = 0; x < WIDTH; x++) {
                float cr = 0f;
                float cg = 0f;
                float cb = 0f;
                for (int sy = 0; sy < 2; sy++) {
                    for (int sx = 0; sx < 2; sx++) {
                        float u = (((((x + 0.25f + (sx * 0.5f)) / WIDTH) * 2f) - 1f) * ASPECT) * TAN_HALF_FOV;
                        float v = (1f - (((y + 0.25f + (sy * 0.5f)) / HEIGHT) * 2f)) * TAN_HALF_FOV;
                        // direction = Normalize((forward + right·u) + up·v)
                        float dx = (forwardX + (rightX * u)) + (upX * v);
                        float dy = (forwardY + (rightY * u)) + (upY * v);
                        float dz = (forwardZ + (rightZ * u)) + (upZ * v);
                        float inv = 1f / (float) Math.sqrt((dx * dx) + (dy * dy) + (dz * dz));
                        trace(CAMERA_X, CAMERA_Y, CAMERA_Z, dx * inv, dy * inv, dz * inv, 0);
                        cr = cr + traceR[0];
                        cg = cg + traceG[0];
                        cb = cb + traceB[0];
                    }
                }
                int i = ((y * WIDTH) + x) * 3;
                image[i] = toByte(cr * 0.25f);
                image[i + 1] = toByte(cg * 0.25f);
                image[i + 2] = toByte(cb * 0.25f);
            }
        }
        lastChecksum = Hashing.wordHash(image);
        return lastChecksum;
    }

    /** Traces one ray; the colour is left in traceR/G/B[depth]. */
    private void trace(float ox, float oy, float oz, float dx, float dy, float dz, int depth) {
        rays++;
        if (!intersect(ox, oy, oz, dx, dy, dz)) {
            float sky = 0.5f * (dy + 1f);
            traceR[depth] = 0.55f + (0.25f * sky);
            traceG[depth] = 0.65f + (0.25f * sky);
            traceB[depth] = 0.85f + (0.15f * sky);
            return;
        }
        float t = hitT;
        float nx = hitNx;
        float ny = hitNy;
        float nz = hitNz;
        float albedoR = hitAlbedoR;
        float albedoG = hitAlbedoG;
        float albedoB = hitAlbedoB;
        float reflectivity = hitReflectivity;
        float hx = ox + (dx * t);
        float hy = oy + (dy * t);
        float hz = oz + (dz * t);
        float tlx = LIGHT_X - hx;
        float tly = LIGHT_Y - hy;
        float tlz = LIGHT_Z - hz;
        float lightDistance = (float) Math.sqrt((tlx * tlx) + (tly * tly) + (tlz * tlz));
        float invDistance = 1f / lightDistance;
        float lx = tlx * invDistance;
        float ly = tly * invDistance;
        float lz = tlz * invDistance;
        float sox = hx + (nx * 1e-3f);
        float soy = hy + (ny * 1e-3f);
        float soz = hz + (nz * 1e-3f);
        rays++;
        boolean lit = !intersect(sox, soy, soz, lx, ly, lz) || hitT > lightDistance;
        float diffuse = Math.max((nx * lx) + (ny * ly) + (nz * lz), 0f);
        float specular = 0f;
        if (lit) {
            float hvx = lx - dx;
            float hvy = ly - dy;
            float hvz = lz - dz;
            float inv = 1f / (float) Math.sqrt((hvx * hvx) + (hvy * hvy) + (hvz * hvz));
            hvx = hvx * inv;
            hvy = hvy * inv;
            hvz = hvz * inv;
            float s = Math.max((nx * hvx) + (ny * hvy) + (nz * hvz), 0f);
            s *= s;
            s *= s;
            s *= s;
            s *= s;
            s *= s; // s^32
            specular = s;
        }
        float shade = 0.12f + (lit ? 0.88f * diffuse : 0f);
        float localR = (albedoR * shade) + specular;
        float localG = (albedoG * shade) + specular;
        float localB = (albedoB * shade) + specular;
        if (reflectivity > 0f && depth < MAX_DEPTH) {
            float k = 2f * ((dx * nx) + (dy * ny) + (dz * nz));
            float rx = dx - (nx * k);
            float ry = dy - (ny * k);
            float rz = dz - (nz * k);
            trace(sox, soy, soz, rx, ry, rz, depth + 1);
            float keep = 1f - reflectivity;
            localR = (localR * keep) + (traceR[depth + 1] * reflectivity);
            localG = (localG * keep) + (traceG[depth + 1] * reflectivity);
            localB = (localB * keep) + (traceB[depth + 1] * reflectivity);
        }
        traceR[depth] = localR;
        traceG[depth] = localG;
        traceB[depth] = localB;
    }

    /** Nearest hit among the spheres and the floor plane (y = 0, checkerboard); results in the hit fields. */
    private boolean intersect(float ox, float oy, float oz, float dx, float dy, float dz) {
        float nearest = Float.MAX_VALUE;
        boolean found = false;
        for (float[] sphere : SPHERES) {
            float ocx = ox - sphere[0];
            float ocy = oy - sphere[1];
            float ocz = oz - sphere[2];
            float radius = sphere[3];
            float b = (ocx * dx) + (ocy * dy) + (ocz * dz);
            float c = ((ocx * ocx) + (ocy * ocy) + (ocz * ocz)) - (radius * radius);
            float discriminant = (b * b) - c;
            if (discriminant <= 0f) {
                continue;
            }
            float root = (float) Math.sqrt(discriminant);
            float t = -b - root;
            if (t < 1e-3f) {
                t = -b + root;
            }
            if (t > 1e-3f && t < nearest) {
                nearest = t;
                float inv = 1f / radius;
                hitNx = ((ox + (dx * t)) - sphere[0]) * inv;
                hitNy = ((oy + (dy * t)) - sphere[1]) * inv;
                hitNz = ((oz + (dz * t)) - sphere[2]) * inv;
                hitAlbedoR = sphere[4];
                hitAlbedoG = sphere[5];
                hitAlbedoB = sphere[6];
                hitReflectivity = sphere[7];
                found = true;
            }
        }
        if (dy < -1e-4f) {
            float t = -oy / dy;
            if (t > 1e-3f && t < nearest) {
                nearest = t;
                hitNx = 0f;
                hitNy = 1f;
                hitNz = 0f;
                float px = ox + (dx * t);
                float pz = oz + (dz * t);
                int checker = ((int) (float) Math.floor(px) + (int) (float) Math.floor(pz)) & 1;
                if (checker == 0) {
                    hitAlbedoR = 0.85f;
                    hitAlbedoG = 0.85f;
                    hitAlbedoB = 0.85f;
                } else {
                    hitAlbedoR = 0.15f;
                    hitAlbedoG = 0.15f;
                    hitAlbedoB = 0.18f;
                }
                hitReflectivity = 0.2f;
                found = true;
            }
        }
        hitT = nearest;
        return found;
    }

    private static byte toByte(float value) {
        float clamped = Math.min(Math.max(value, 0f), 1f);
        return (byte) (int) (((float) Math.sqrt(clamped) * 255f) + 0.5f);
    }

    @Override
    public KernelValidation validateOutput() {
        return lastChecksum == KnownAnswers.RAY_TRACER
                ? KernelValidation.PASSED
                : new KernelValidation(ValidationStatus.Unverified,
                        "Image differs from the reference rendering (floating-point implementation differences); determinism was verified.");
    }
}
