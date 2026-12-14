package io.github.hardwarebenchmark.java.gpu;

import android.opengl.GLES30;

/** Attribute-less draws: shaders derive the vertex from gl_VertexID (full-screen triangle, instanced quads). */
final class EmptyVertexArray implements AutoCloseable {
    final int handle;

    EmptyVertexArray() {
        int[] name = new int[1];
        GLES30.glGenVertexArrays(1, name, 0);
        handle = name[0];
    }

    void bind() {
        GLES30.glBindVertexArray(handle);
    }

    @Override
    public void close() {
        GLES30.glDeleteVertexArrays(1, new int[] {handle}, 0);
    }
}
