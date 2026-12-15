package io.github.hardwarebenchmark.java.gpu;

/**
 * 4×4 matrices as float[16] in the memory order of System.Numerics.Matrix4x4 (row vectors, M11 M12 M13 M14 M21...),
 * which is the column-major order OpenGL expects: they are uploaded without transposition, exactly as the .NET engine
 * uploads its matrices. {@link #multiply} follows Matrix4x4's operator *: a * b applies a, then b.
 */
final class GpuMath {
    static final float PI = (float) Math.PI;

    private GpuMath() {
    }

    /** OpenGL clip space (z in [-w, w]). */
    static void perspective(float[] m, float fieldOfViewY, float aspect, float near, float far) {
        float f = 1f / (float) Math.tan(fieldOfViewY / 2f);
        set(m,
                f / aspect, 0, 0, 0,
                0, f, 0, 0,
                0, 0, (far + near) / (near - far), -1,
                0, 0, 2f * far * near / (near - far), 0);
    }

    static void orthographic(float[] m, float left, float right, float bottom, float top, float near, float far) {
        set(m,
                2f / (right - left), 0, 0, 0,
                0, 2f / (top - bottom), 0, 0,
                0, 0, -2f / (far - near), 0,
                -(right + left) / (right - left), -(top + bottom) / (top - bottom), -(far + near) / (far - near), 1);
    }

    /** Matrix4x4.CreateLookAt (right-handed). */
    static void lookAt(float[] m, float eyeX, float eyeY, float eyeZ, float targetX, float targetY, float targetZ,
            float upX, float upY, float upZ) {
        float[] z = normalize(eyeX - targetX, eyeY - targetY, eyeZ - targetZ);
        float[] x = normalize(cross(upX, upY, upZ, z[0], z[1], z[2]));
        float[] y = cross(z[0], z[1], z[2], x[0], x[1], x[2]);
        set(m,
                x[0], y[0], z[0], 0,
                x[1], y[1], z[1], 0,
                x[2], y[2], z[2], 0,
                -dot(x, eyeX, eyeY, eyeZ), -dot(y, eyeX, eyeY, eyeZ), -dot(z, eyeX, eyeY, eyeZ), 1);
    }

    /** result = a * b (Matrix4x4 semantics). {@code result} must not be {@code a} or {@code b}. */
    static void multiply(float[] result, float[] a, float[] b) {
        for (int i = 0; i < 4; i++) {
            for (int j = 0; j < 4; j++) {
                result[i * 4 + j] = a[i * 4] * b[j] + a[i * 4 + 1] * b[4 + j] + a[i * 4 + 2] * b[8 + j] + a[i * 4 + 3] * b[12 + j];
            }
        }
    }

    /** Animation time of a frame: animation advances by 1/60 s per frame, never by wall-clock time. */
    static float time(int frame) {
        return frame / 60f;
    }

    static float[] normalize(float x, float y, float z) {
        float length = (float) Math.sqrt(x * x + y * y + z * z);
        return new float[] {x / length, y / length, z / length};
    }

    static float[] normalize(float[] v) {
        return normalize(v[0], v[1], v[2]);
    }

    static float[] cross(float ax, float ay, float az, float bx, float by, float bz) {
        return new float[] {ay * bz - az * by, az * bx - ax * bz, ax * by - ay * bx};
    }

    private static float dot(float[] a, float x, float y, float z) {
        return a[0] * x + a[1] * y + a[2] * z;
    }

    private static void set(float[] m, float... values) {
        System.arraycopy(values, 0, m, 0, 16);
    }
}
