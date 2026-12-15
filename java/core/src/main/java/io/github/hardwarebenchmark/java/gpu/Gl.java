package io.github.hardwarebenchmark.java.gpu;

import java.nio.Buffer;

/**
 * Static access to the installed {@link GlBackend}, with the OpenGL constants the workloads use (the same values in
 * OpenGL and OpenGL ES). The workloads read like Android's GLES code: {@code Gl.glBindBuffer(Gl.GL_ARRAY_BUFFER, id)}.
 */
@SuppressWarnings("unused")
public final class Gl {
    public static final int GL_NONE = 0x0000;
    public static final int GL_NO_ERROR = 0x0000;
    public static final int GL_MAP_READ_BIT = 0x0001;
    public static final int GL_ONE = 0x0001;
    public static final int GL_SYNC_FLUSH_COMMANDS_BIT = 0x0001;
    public static final int GL_TRIANGLES = 0x0004;
    public static final int GL_TRIANGLE_STRIP = 0x0005;
    public static final int GL_PATCHES = 0x000E;
    public static final int GL_DEPTH_BUFFER_BIT = 0x0100;
    public static final int GL_BUFFER_UPDATE_BARRIER_BIT = 0x0200;
    public static final int GL_LESS = 0x0201;
    public static final int GL_LEQUAL = 0x0203;
    public static final int GL_SRC_ALPHA = 0x0302;
    public static final int GL_ONE_MINUS_SRC_ALPHA = 0x0303;
    public static final int GL_BACK = 0x0405;
    public static final int GL_OUT_OF_MEMORY = 0x0505;
    public static final int GL_CW = 0x0900;
    public static final int GL_CCW = 0x0901;
    public static final int GL_CULL_FACE = 0x0B44;
    public static final int GL_DEPTH_TEST = 0x0B71;
    public static final int GL_BLEND = 0x0BE2;
    public static final int GL_PACK_ALIGNMENT = 0x0D05;
    public static final int GL_MAX_TEXTURE_SIZE = 0x0D33;
    public static final int GL_TEXTURE_2D = 0x0DE1;
    public static final int GL_UNSIGNED_BYTE = 0x1401;
    public static final int GL_UNSIGNED_INT = 0x1405;
    public static final int GL_FLOAT = 0x1406;
    public static final int GL_DEPTH_COMPONENT = 0x1902;
    public static final int GL_RGBA = 0x1908;
    public static final int GL_VENDOR = 0x1F00;
    public static final int GL_RENDERER = 0x1F01;
    public static final int GL_VERSION = 0x1F02;
    public static final int GL_EXTENSIONS = 0x1F03;
    public static final int GL_SHADER_STORAGE_BARRIER_BIT = 0x2000;
    public static final int GL_LINEAR = 0x2601;
    public static final int GL_LINEAR_MIPMAP_LINEAR = 0x2703;
    public static final int GL_TEXTURE_MAG_FILTER = 0x2800;
    public static final int GL_TEXTURE_MIN_FILTER = 0x2801;
    public static final int GL_TEXTURE_WRAP_S = 0x2802;
    public static final int GL_TEXTURE_WRAP_T = 0x2803;
    public static final int GL_COLOR_BUFFER_BIT = 0x4000;
    public static final int GL_POLYGON_OFFSET_FILL = 0x8037;
    public static final int GL_RGBA8 = 0x8058;
    public static final int GL_CLAMP_TO_EDGE = 0x812F;
    public static final int GL_DEPTH_COMPONENT24 = 0x81A6;
    public static final int GL_MAJOR_VERSION = 0x821B;
    public static final int GL_MINOR_VERSION = 0x821C;
    public static final int GL_NUM_EXTENSIONS = 0x821D;
    public static final int GL_TEXTURE0 = 0x84C0;
    public static final int GL_TEXTURE1 = 0x84C1;
    public static final int GL_TEXTURE2 = 0x84C2;
    public static final int GL_MAX_RENDERBUFFER_SIZE = 0x84E8;
    public static final int GL_TEXTURE_COMPARE_MODE = 0x884C;
    public static final int GL_TEXTURE_COMPARE_FUNC = 0x884D;
    public static final int GL_COMPARE_REF_TO_TEXTURE = 0x884E;
    public static final int GL_ARRAY_BUFFER = 0x8892;
    public static final int GL_ELEMENT_ARRAY_BUFFER = 0x8893;
    public static final int GL_STREAM_DRAW = 0x88E0;
    public static final int GL_STATIC_DRAW = 0x88E4;
    public static final int GL_DYNAMIC_COPY = 0x88EA;
    public static final int GL_FRAGMENT_SHADER = 0x8B30;
    public static final int GL_VERTEX_SHADER = 0x8B31;
    public static final int GL_COMPILE_STATUS = 0x8B81;
    public static final int GL_LINK_STATUS = 0x8B82;
    public static final int GL_SHADING_LANGUAGE_VERSION = 0x8B8C;
    public static final int GL_FRAMEBUFFER_COMPLETE = 0x8CD5;
    public static final int GL_COLOR_ATTACHMENT0 = 0x8CE0;
    public static final int GL_DEPTH_ATTACHMENT = 0x8D00;
    public static final int GL_FRAMEBUFFER = 0x8D40;
    public static final int GL_RENDERBUFFER = 0x8D41;
    public static final int GL_MAX_SAMPLES = 0x8D57;
    public static final int GL_PATCH_VERTICES = 0x8E72;
    public static final int GL_MAX_TESS_GEN_LEVEL = 0x8E7E;
    public static final int GL_TESS_EVALUATION_SHADER = 0x8E87;
    public static final int GL_TESS_CONTROL_SHADER = 0x8E88;
    public static final int GL_COPY_READ_BUFFER = 0x8F36;
    public static final int GL_COPY_WRITE_BUFFER = 0x8F37;
    public static final int GL_SHADER_STORAGE_BUFFER = 0x90D2;
    public static final int GL_MAX_SHADER_STORAGE_BLOCK_SIZE = 0x90DE;
    public static final int GL_SHADER_STORAGE_BUFFER_OFFSET_ALIGNMENT = 0x90DF;
    public static final int GL_MAX_COMPUTE_WORK_GROUP_INVOCATIONS = 0x90EB;
    public static final int GL_SYNC_GPU_COMMANDS_COMPLETE = 0x9117;
    public static final int GL_ALREADY_SIGNALED = 0x911A;
    public static final int GL_TIMEOUT_EXPIRED = 0x911B;
    public static final int GL_CONDITION_SATISFIED = 0x911C;
    public static final int GL_COMPUTE_SHADER = 0x91B9;

    private static volatile GlBackend backend;

    private Gl() {
    }

    /** Installs the platform's OpenGL functions (once, at start-up). */
    public static void install(GlBackend value) {
        backend = value;
    }

    public static boolean isInstalled() {
        return backend != null;
    }

    private static GlBackend backend() {
        GlBackend current = backend;
        if (current == null) {
            throw new GpuWorkloadException("No OpenGL implementation is installed on this platform.");
        }
        return current;
    }

    public static void glActiveTexture(int texture) {
        backend().glActiveTexture(texture);
    }

    public static void glAttachShader(int program, int shader) {
        backend().glAttachShader(program, shader);
    }

    public static void glBindBuffer(int target, int buffer) {
        backend().glBindBuffer(target, buffer);
    }

    public static void glBindBufferBase(int target, int index, int buffer) {
        backend().glBindBufferBase(target, index, buffer);
    }

    public static void glBindBufferRange(int target, int index, int buffer, int offset, int size) {
        backend().glBindBufferRange(target, index, buffer, offset, size);
    }

    public static void glBindFramebuffer(int target, int framebuffer) {
        backend().glBindFramebuffer(target, framebuffer);
    }

    public static void glBindRenderbuffer(int target, int renderbuffer) {
        backend().glBindRenderbuffer(target, renderbuffer);
    }

    public static void glBindTexture(int target, int texture) {
        backend().glBindTexture(target, texture);
    }

    public static void glBindVertexArray(int array) {
        backend().glBindVertexArray(array);
    }

    public static void glBlendFunc(int sfactor, int dfactor) {
        backend().glBlendFunc(sfactor, dfactor);
    }

    public static void glBufferData(int target, int size, Buffer data, int usage) {
        backend().glBufferData(target, size, data, usage);
    }

    public static void glBufferSubData(int target, int offset, int size, Buffer data) {
        backend().glBufferSubData(target, offset, size, data);
    }

    public static int glCheckFramebufferStatus(int target) {
        return backend().glCheckFramebufferStatus(target);
    }

    public static void glClear(int mask) {
        backend().glClear(mask);
    }

    public static void glClearColor(float red, float green, float blue, float alpha) {
        backend().glClearColor(red, green, blue, alpha);
    }

    public static int glClientWaitSync(long sync, int flags, long timeout) {
        return backend().glClientWaitSync(sync, flags, timeout);
    }

    public static void glCompileShader(int shader) {
        backend().glCompileShader(shader);
    }

    public static int glCreateProgram() {
        return backend().glCreateProgram();
    }

    public static int glCreateShader(int type) {
        return backend().glCreateShader(type);
    }

    public static void glCullFace(int mode) {
        backend().glCullFace(mode);
    }

    public static void glDeleteBuffers(int n, int[] buffers, int offset) {
        backend().glDeleteBuffers(n, buffers, offset);
    }

    public static void glDeleteFramebuffers(int n, int[] framebuffers, int offset) {
        backend().glDeleteFramebuffers(n, framebuffers, offset);
    }

    public static void glDeleteProgram(int program) {
        backend().glDeleteProgram(program);
    }

    public static void glDeleteRenderbuffers(int n, int[] renderbuffers, int offset) {
        backend().glDeleteRenderbuffers(n, renderbuffers, offset);
    }

    public static void glDeleteShader(int shader) {
        backend().glDeleteShader(shader);
    }

    public static void glDeleteSync(long sync) {
        backend().glDeleteSync(sync);
    }

    public static void glDeleteTextures(int n, int[] textures, int offset) {
        backend().glDeleteTextures(n, textures, offset);
    }

    public static void glDeleteVertexArrays(int n, int[] arrays, int offset) {
        backend().glDeleteVertexArrays(n, arrays, offset);
    }

    public static void glDepthFunc(int func) {
        backend().glDepthFunc(func);
    }

    public static void glDisable(int cap) {
        backend().glDisable(cap);
    }

    public static void glDispatchCompute(int groupsX, int groupsY, int groupsZ) {
        backend().glDispatchCompute(groupsX, groupsY, groupsZ);
    }

    public static void glDrawArrays(int mode, int first, int count) {
        backend().glDrawArrays(mode, first, count);
    }

    public static void glDrawArraysInstanced(int mode, int first, int count, int instancecount) {
        backend().glDrawArraysInstanced(mode, first, count, instancecount);
    }

    public static void glDrawBuffers(int n, int[] bufs, int offset) {
        backend().glDrawBuffers(n, bufs, offset);
    }

    public static void glDrawElementsInstanced(int mode, int count, int type, int offset, int instancecount) {
        backend().glDrawElementsInstanced(mode, count, type, offset, instancecount);
    }

    public static void glEnable(int cap) {
        backend().glEnable(cap);
    }

    public static void glEnableVertexAttribArray(int index) {
        backend().glEnableVertexAttribArray(index);
    }

    public static long glFenceSync(int condition, int flags) {
        return backend().glFenceSync(condition, flags);
    }

    public static void glFinish() {
        backend().glFinish();
    }

    public static void glFlush() {
        backend().glFlush();
    }

    public static void glFramebufferRenderbuffer(int target, int attachment, int renderbuffertarget, int renderbuffer) {
        backend().glFramebufferRenderbuffer(target, attachment, renderbuffertarget, renderbuffer);
    }

    public static void glFramebufferTexture2D(int target, int attachment, int textarget, int texture, int level) {
        backend().glFramebufferTexture2D(target, attachment, textarget, texture, level);
    }

    public static void glFrontFace(int mode) {
        backend().glFrontFace(mode);
    }

    public static void glGenBuffers(int n, int[] buffers, int offset) {
        backend().glGenBuffers(n, buffers, offset);
    }

    public static void glGenFramebuffers(int n, int[] framebuffers, int offset) {
        backend().glGenFramebuffers(n, framebuffers, offset);
    }

    public static void glGenRenderbuffers(int n, int[] renderbuffers, int offset) {
        backend().glGenRenderbuffers(n, renderbuffers, offset);
    }

    public static void glGenTextures(int n, int[] textures, int offset) {
        backend().glGenTextures(n, textures, offset);
    }

    public static void glGenVertexArrays(int n, int[] arrays, int offset) {
        backend().glGenVertexArrays(n, arrays, offset);
    }

    public static void glGenerateMipmap(int target) {
        backend().glGenerateMipmap(target);
    }

    public static int glGetError() {
        return backend().glGetError();
    }

    public static void glGetInteger64v(int pname, long[] params, int offset) {
        backend().glGetInteger64v(pname, params, offset);
    }

    public static void glGetIntegerv(int pname, int[] params, int offset) {
        backend().glGetIntegerv(pname, params, offset);
    }

    public static String glGetProgramInfoLog(int program) {
        return backend().glGetProgramInfoLog(program);
    }

    public static void glGetProgramiv(int program, int pname, int[] params, int offset) {
        backend().glGetProgramiv(program, pname, params, offset);
    }

    public static String glGetShaderInfoLog(int shader) {
        return backend().glGetShaderInfoLog(shader);
    }

    public static void glGetShaderiv(int shader, int pname, int[] params, int offset) {
        backend().glGetShaderiv(shader, pname, params, offset);
    }

    public static String glGetString(int name) {
        return backend().glGetString(name);
    }

    public static String glGetStringi(int name, int index) {
        return backend().glGetStringi(name, index);
    }

    public static int glGetUniformLocation(int program, String name) {
        return backend().glGetUniformLocation(program, name);
    }

    public static void glLinkProgram(int program) {
        backend().glLinkProgram(program);
    }

    public static Buffer glMapBufferRange(int target, int offset, int length, int access) {
        return backend().glMapBufferRange(target, offset, length, access);
    }

    public static void glMemoryBarrier(int barriers) {
        backend().glMemoryBarrier(barriers);
    }

    public static void glPatchParameteri(int pname, int value) {
        backend().glPatchParameteri(pname, value);
    }

    public static void glPixelStorei(int pname, int param) {
        backend().glPixelStorei(pname, param);
    }

    public static void glPolygonOffset(float factor, float units) {
        backend().glPolygonOffset(factor, units);
    }

    public static void glReadBuffer(int src) {
        backend().glReadBuffer(src);
    }

    public static void glReadPixels(int x, int y, int width, int height, int format, int type, Buffer pixels) {
        backend().glReadPixels(x, y, width, height, format, type, pixels);
    }

    public static void glRenderbufferStorage(int target, int internalformat, int width, int height) {
        backend().glRenderbufferStorage(target, internalformat, width, height);
    }

    public static void glShaderSource(int shader, String source) {
        backend().glShaderSource(shader, source);
    }

    public static void glTexImage2D(int target, int level, int internalformat, int width, int height, int border, int format, int type, Buffer pixels) {
        backend().glTexImage2D(target, level, internalformat, width, height, border, format, type, pixels);
    }

    public static void glTexParameteri(int target, int pname, int param) {
        backend().glTexParameteri(target, pname, param);
    }

    public static void glUniform1f(int location, float v0) {
        backend().glUniform1f(location, v0);
    }

    public static void glUniform1i(int location, int v0) {
        backend().glUniform1i(location, v0);
    }

    public static void glUniform1ui(int location, int v0) {
        backend().glUniform1ui(location, v0);
    }

    public static void glUniform2f(int location, float v0, float v1) {
        backend().glUniform2f(location, v0, v1);
    }

    public static void glUniform3f(int location, float v0, float v1, float v2) {
        backend().glUniform3f(location, v0, v1, v2);
    }

    public static void glUniform4fv(int location, int count, float[] value, int offset) {
        backend().glUniform4fv(location, count, value, offset);
    }

    public static void glUniformMatrix4fv(int location, int count, boolean transpose, float[] value, int offset) {
        backend().glUniformMatrix4fv(location, count, transpose, value, offset);
    }

    public static boolean glUnmapBuffer(int target) {
        return backend().glUnmapBuffer(target);
    }

    public static void glUseProgram(int program) {
        backend().glUseProgram(program);
    }

    public static void glVertexAttribPointer(int index, int size, int type, boolean normalized, int stride, int offset) {
        backend().glVertexAttribPointer(index, size, type, normalized, stride, offset);
    }

    public static void glViewport(int x, int y, int width, int height) {
        backend().glViewport(x, y, width, height);
    }
}
