package io.github.hardwarebenchmark.java.gpu;


/** Attribute-less draws: shaders derive the vertex from gl_VertexID (full-screen triangle, instanced quads). */
final class EmptyVertexArray implements AutoCloseable {
    final int handle;

    EmptyVertexArray() {
        int[] name = new int[1];
        Gl.glGenVertexArrays(1, name, 0);
        handle = name[0];
    }

    void bind() {
        Gl.glBindVertexArray(handle);
    }

    @Override
    public void close() {
        Gl.glDeleteVertexArrays(1, new int[] {handle}, 0);
    }
}
