package io.github.hardwarebenchmark.java.gpu;

import android.opengl.GLES20;
import android.opengl.GLES30;

import java.nio.Buffer;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.nio.FloatBuffer;
import java.nio.IntBuffer;

/** Indexed triangle mesh: position (location 0) and normal (location 1), 24 bytes per vertex. */
final class Mesh implements AutoCloseable {
    final int vertexArray;
    final int indexCount;
    private final int vertexBuffer;
    private final int indexBuffer;

    private Mesh(int vertexArray, int vertexBuffer, int indexBuffer, int indexCount) {
        this.vertexArray = vertexArray;
        this.vertexBuffer = vertexBuffer;
        this.indexBuffer = indexBuffer;
        this.indexCount = indexCount;
    }

    int triangleCount() {
        return indexCount / 3;
    }

    static Mesh create(float[] vertices, int[] indices) {
        int[] name = new int[1];
        GLES30.glGenVertexArrays(1, name, 0);
        int vertexArray = name[0];
        GLES30.glBindVertexArray(vertexArray);
        GLES20.glGenBuffers(1, name, 0);
        int vertexBuffer = name[0];
        GLES20.glBindBuffer(GLES20.GL_ARRAY_BUFFER, vertexBuffer);
        FloatBuffer vertexData = ByteBuffer.allocateDirect(vertices.length * 4).order(ByteOrder.nativeOrder()).asFloatBuffer();
        vertexData.put(vertices);
        ((Buffer) vertexData).position(0);
        GLES20.glBufferData(GLES20.GL_ARRAY_BUFFER, vertices.length * 4, vertexData, GLES20.GL_STATIC_DRAW);
        GLES20.glGenBuffers(1, name, 0);
        int indexBuffer = name[0];
        GLES20.glBindBuffer(GLES20.GL_ELEMENT_ARRAY_BUFFER, indexBuffer);
        IntBuffer indexData = ByteBuffer.allocateDirect(indices.length * 4).order(ByteOrder.nativeOrder()).asIntBuffer();
        indexData.put(indices);
        ((Buffer) indexData).position(0);
        GLES20.glBufferData(GLES20.GL_ELEMENT_ARRAY_BUFFER, indices.length * 4, indexData, GLES20.GL_STATIC_DRAW);
        GLES20.glEnableVertexAttribArray(0);
        GLES20.glVertexAttribPointer(0, 3, GLES20.GL_FLOAT, false, 24, 0);
        GLES20.glEnableVertexAttribArray(1);
        GLES20.glVertexAttribPointer(1, 3, GLES20.GL_FLOAT, false, 24, 12);
        GLES30.glBindVertexArray(0);
        return new Mesh(vertexArray, vertexBuffer, indexBuffer, indices.length);
    }

    void draw(int instances) {
        GLES30.glBindVertexArray(vertexArray);
        GLES30.glDrawElementsInstanced(GLES20.GL_TRIANGLES, indexCount, GLES20.GL_UNSIGNED_INT, 0, instances);
    }

    @Override
    public void close() {
        GLES30.glDeleteVertexArrays(1, new int[] {vertexArray}, 0);
        GLES20.glDeleteBuffers(2, new int[] {vertexBuffer, indexBuffer}, 0);
    }

    /** UV sphere of radius 1. */
    static Mesh sphere(int slices, int stacks) {
        return create(sphereVertices(slices, stacks), gridIndices(slices, stacks));
    }

    static float[] sphereVertices(int slices, int stacks) {
        float[] vertices = new float[(slices + 1) * (stacks + 1) * 6];
        int k = 0;
        for (int y = 0; y <= stacks; y++) {
            float phi = GpuMath.PI * y / stacks;
            for (int x = 0; x <= slices; x++) {
                float theta = 2 * GpuMath.PI * x / slices;
                float nx = (float) Math.sin(phi) * (float) Math.cos(theta);
                float ny = (float) Math.cos(phi);
                float nz = (float) Math.sin(phi) * (float) Math.sin(theta);
                k = put(vertices, k, nx, ny, nz, nx, ny, nz);
            }
        }
        return vertices;
    }

    /** Torus in the XZ plane (major radius {@code major}, tube radius {@code minor}). */
    static Mesh torus(float major, float minor, int segments, int sides) {
        float[] vertices = new float[(segments + 1) * (sides + 1) * 6];
        int k = 0;
        for (int s = 0; s <= sides; s++) {
            // Negative angle: counter-clockwise triangles seen from outside, like the sphere.
            float v = -2 * GpuMath.PI * s / sides;
            for (int i = 0; i <= segments; i++) {
                float u = 2 * GpuMath.PI * i / segments;
                float cosV = (float) Math.cos(v);
                float nx = cosV * (float) Math.cos(u);
                float ny = (float) Math.sin(v);
                float nz = cosV * (float) Math.sin(u);
                float px = (major + minor * cosV) * (float) Math.cos(u);
                float pz = (major + minor * cosV) * (float) Math.sin(u);
                k = put(vertices, k, px, minor * ny, pz, nx, ny, nz);
            }
        }
        return create(vertices, gridIndices(segments, sides));
    }

    /** Horizontal square centred on the origin at y = 0, facing up. */
    static Mesh plane(float halfSize) {
        return create(new float[] {
            -halfSize, 0, -halfSize, 0, 1, 0, halfSize, 0, -halfSize, 0, 1, 0,
            halfSize, 0, halfSize, 0, 1, 0, -halfSize, 0, halfSize, 0, 1, 0,
        }, new int[] {0, 2, 1, 0, 3, 2});
    }

    static int[] gridIndices(int columns, int rows) {
        int[] indices = new int[columns * rows * 6];
        int k = 0;
        int stride = columns + 1;
        for (int y = 0; y < rows; y++) {
            for (int x = 0; x < columns; x++) {
                int a = y * stride + x;
                int b = a + stride;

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

    private static int put(float[] target, int offset, float a, float b, float c, float d, float e, float f) {
        target[offset] = a;
        target[offset + 1] = b;
        target[offset + 2] = c;
        target[offset + 3] = d;
        target[offset + 4] = e;
        target[offset + 5] = f;
        return offset + 6;
    }
}
