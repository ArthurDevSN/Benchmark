package io.github.hardwarebenchmark.java.desktop.gpu;

import io.github.hardwarebenchmark.java.gpu.GlBackend;
import io.github.hardwarebenchmark.java.gpu.GpuWorkloadException;

import java.nio.Buffer;

/**
 * The backend installed on the desktop: forwards each call to the backend of the context current on the calling
 * thread, OpenGL or OpenGL ES (EGL offers both on Linux; a probe and a test may run on two threads). Generated from
 * {@link GlBackend}.
 */
public final class ContextGlBackend implements GlBackend {
    private static final ThreadLocal<GlBackend> CURRENT = new ThreadLocal<>();

    /** Called by a context once it is current on this thread. */
    static void bind(GlBackend backend) {
        CURRENT.set(backend);
    }

    /** Called by a context when it stops being current on this thread. */
    static void unbind() {
        CURRENT.remove();
    }

    private static GlBackend current() {
        GlBackend backend = CURRENT.get();
        if (backend == null) {
            throw new GpuWorkloadException("No OpenGL context is current on this thread.");
        }
        return backend;
    }

    @Override
    public void glActiveTexture(int texture) {
        current().glActiveTexture(texture);
    }

    @Override
    public void glAttachShader(int program, int shader) {
        current().glAttachShader(program, shader);
    }

    @Override
    public void glBindBuffer(int target, int buffer) {
        current().glBindBuffer(target, buffer);
    }

    @Override
    public void glBindBufferBase(int target, int index, int buffer) {
        current().glBindBufferBase(target, index, buffer);
    }

    @Override
    public void glBindBufferRange(int target, int index, int buffer, int offset, int size) {
        current().glBindBufferRange(target, index, buffer, offset, size);
    }

    @Override
    public void glBindFramebuffer(int target, int framebuffer) {
        current().glBindFramebuffer(target, framebuffer);
    }

    @Override
    public void glBindRenderbuffer(int target, int renderbuffer) {
        current().glBindRenderbuffer(target, renderbuffer);
    }

    @Override
    public void glBindTexture(int target, int texture) {
        current().glBindTexture(target, texture);
    }

    @Override
    public void glBindVertexArray(int array) {
        current().glBindVertexArray(array);
    }

    @Override
    public void glBlendFunc(int sfactor, int dfactor) {
        current().glBlendFunc(sfactor, dfactor);
    }

    @Override
    public void glBufferData(int target, int size, Buffer data, int usage) {
        current().glBufferData(target, size, data, usage);
    }

    @Override
    public void glBufferSubData(int target, int offset, int size, Buffer data) {
        current().glBufferSubData(target, offset, size, data);
    }

    @Override
    public int glCheckFramebufferStatus(int target) {
        return current().glCheckFramebufferStatus(target);
    }

    @Override
    public void glClear(int mask) {
        current().glClear(mask);
    }

    @Override
    public void glClearColor(float red, float green, float blue, float alpha) {
        current().glClearColor(red, green, blue, alpha);
    }

    @Override
    public int glClientWaitSync(long sync, int flags, long timeout) {
        return current().glClientWaitSync(sync, flags, timeout);
    }

    @Override
    public void glCompileShader(int shader) {
        current().glCompileShader(shader);
    }

    @Override
    public int glCreateProgram() {
        return current().glCreateProgram();
    }

    @Override
    public int glCreateShader(int type) {
        return current().glCreateShader(type);
    }

    @Override
    public void glCullFace(int mode) {
        current().glCullFace(mode);
    }

    @Override
    public void glDeleteBuffers(int n, int[] buffers, int offset) {
        current().glDeleteBuffers(n, buffers, offset);
    }

    @Override
    public void glDeleteFramebuffers(int n, int[] framebuffers, int offset) {
        current().glDeleteFramebuffers(n, framebuffers, offset);
    }

    @Override
    public void glDeleteProgram(int program) {
        current().glDeleteProgram(program);
    }

    @Override
    public void glDeleteRenderbuffers(int n, int[] renderbuffers, int offset) {
        current().glDeleteRenderbuffers(n, renderbuffers, offset);
    }

    @Override
    public void glDeleteShader(int shader) {
        current().glDeleteShader(shader);
    }

    @Override
    public void glDeleteSync(long sync) {
        current().glDeleteSync(sync);
    }

    @Override
    public void glDeleteTextures(int n, int[] textures, int offset) {
        current().glDeleteTextures(n, textures, offset);
    }

    @Override
    public void glDeleteVertexArrays(int n, int[] arrays, int offset) {
        current().glDeleteVertexArrays(n, arrays, offset);
    }

    @Override
    public void glDepthFunc(int func) {
        current().glDepthFunc(func);
    }

    @Override
    public void glDisable(int cap) {
        current().glDisable(cap);
    }

    @Override
    public void glDispatchCompute(int groupsX, int groupsY, int groupsZ) {
        current().glDispatchCompute(groupsX, groupsY, groupsZ);
    }

    @Override
    public void glDrawArrays(int mode, int first, int count) {
        current().glDrawArrays(mode, first, count);
    }

    @Override
    public void glDrawArraysInstanced(int mode, int first, int count, int instancecount) {
        current().glDrawArraysInstanced(mode, first, count, instancecount);
    }

    @Override
    public void glDrawBuffers(int n, int[] bufs, int offset) {
        current().glDrawBuffers(n, bufs, offset);
    }

    @Override
    public void glDrawElementsInstanced(int mode, int count, int type, int offset, int instancecount) {
        current().glDrawElementsInstanced(mode, count, type, offset, instancecount);
    }

    @Override
    public void glEnable(int cap) {
        current().glEnable(cap);
    }

    @Override
    public void glEnableVertexAttribArray(int index) {
        current().glEnableVertexAttribArray(index);
    }

    @Override
    public long glFenceSync(int condition, int flags) {
        return current().glFenceSync(condition, flags);
    }

    @Override
    public void glFinish() {
        current().glFinish();
    }

    @Override
    public void glFlush() {
        current().glFlush();
    }

    @Override
    public void glFramebufferRenderbuffer(int target, int attachment, int renderbuffertarget, int renderbuffer) {
        current().glFramebufferRenderbuffer(target, attachment, renderbuffertarget, renderbuffer);
    }

    @Override
    public void glFramebufferTexture2D(int target, int attachment, int textarget, int texture, int level) {
        current().glFramebufferTexture2D(target, attachment, textarget, texture, level);
    }

    @Override
    public void glFrontFace(int mode) {
        current().glFrontFace(mode);
    }

    @Override
    public void glGenBuffers(int n, int[] buffers, int offset) {
        current().glGenBuffers(n, buffers, offset);
    }

    @Override
    public void glGenFramebuffers(int n, int[] framebuffers, int offset) {
        current().glGenFramebuffers(n, framebuffers, offset);
    }

    @Override
    public void glGenRenderbuffers(int n, int[] renderbuffers, int offset) {
        current().glGenRenderbuffers(n, renderbuffers, offset);
    }

    @Override
    public void glGenTextures(int n, int[] textures, int offset) {
        current().glGenTextures(n, textures, offset);
    }

    @Override
    public void glGenVertexArrays(int n, int[] arrays, int offset) {
        current().glGenVertexArrays(n, arrays, offset);
    }

    @Override
    public void glGenerateMipmap(int target) {
        current().glGenerateMipmap(target);
    }

    @Override
    public int glGetError() {
        return current().glGetError();
    }

    @Override
    public void glGetInteger64v(int pname, long[] params, int offset) {
        current().glGetInteger64v(pname, params, offset);
    }

    @Override
    public void glGetIntegerv(int pname, int[] params, int offset) {
        current().glGetIntegerv(pname, params, offset);
    }

    @Override
    public String glGetProgramInfoLog(int program) {
        return current().glGetProgramInfoLog(program);
    }

    @Override
    public void glGetProgramiv(int program, int pname, int[] params, int offset) {
        current().glGetProgramiv(program, pname, params, offset);
    }

    @Override
    public String glGetShaderInfoLog(int shader) {
        return current().glGetShaderInfoLog(shader);
    }

    @Override
    public void glGetShaderiv(int shader, int pname, int[] params, int offset) {
        current().glGetShaderiv(shader, pname, params, offset);
    }

    @Override
    public String glGetString(int name) {
        return current().glGetString(name);
    }

    @Override
    public String glGetStringi(int name, int index) {
        return current().glGetStringi(name, index);
    }

    @Override
    public int glGetUniformLocation(int program, String name) {
        return current().glGetUniformLocation(program, name);
    }

    @Override
    public void glLinkProgram(int program) {
        current().glLinkProgram(program);
    }

    @Override
    public Buffer glMapBufferRange(int target, int offset, int length, int access) {
        return current().glMapBufferRange(target, offset, length, access);
    }

    @Override
    public void glMemoryBarrier(int barriers) {
        current().glMemoryBarrier(barriers);
    }

    @Override
    public void glPatchParameteri(int pname, int value) {
        current().glPatchParameteri(pname, value);
    }

    @Override
    public void glPixelStorei(int pname, int param) {
        current().glPixelStorei(pname, param);
    }

    @Override
    public void glPolygonOffset(float factor, float units) {
        current().glPolygonOffset(factor, units);
    }

    @Override
    public void glReadBuffer(int src) {
        current().glReadBuffer(src);
    }

    @Override
    public void glReadPixels(int x, int y, int width, int height, int format, int type, Buffer pixels) {
        current().glReadPixels(x, y, width, height, format, type, pixels);
    }

    @Override
    public void glRenderbufferStorage(int target, int internalformat, int width, int height) {
        current().glRenderbufferStorage(target, internalformat, width, height);
    }

    @Override
    public void glShaderSource(int shader, String source) {
        current().glShaderSource(shader, source);
    }

    @Override
    public void glTexImage2D(int target, int level, int internalformat, int width, int height, int border, int format, int type, Buffer pixels) {
        current().glTexImage2D(target, level, internalformat, width, height, border, format, type, pixels);
    }

    @Override
    public void glTexParameteri(int target, int pname, int param) {
        current().glTexParameteri(target, pname, param);
    }

    @Override
    public void glUniform1f(int location, float v0) {
        current().glUniform1f(location, v0);
    }

    @Override
    public void glUniform1i(int location, int v0) {
        current().glUniform1i(location, v0);
    }

    @Override
    public void glUniform1ui(int location, int v0) {
        current().glUniform1ui(location, v0);
    }

    @Override
    public void glUniform2f(int location, float v0, float v1) {
        current().glUniform2f(location, v0, v1);
    }

    @Override
    public void glUniform3f(int location, float v0, float v1, float v2) {
        current().glUniform3f(location, v0, v1, v2);
    }

    @Override
    public void glUniform4fv(int location, int count, float[] value, int offset) {
        current().glUniform4fv(location, count, value, offset);
    }

    @Override
    public void glUniformMatrix4fv(int location, int count, boolean transpose, float[] value, int offset) {
        current().glUniformMatrix4fv(location, count, transpose, value, offset);
    }

    @Override
    public boolean glUnmapBuffer(int target) {
        return current().glUnmapBuffer(target);
    }

    @Override
    public void glUseProgram(int program) {
        current().glUseProgram(program);
    }

    @Override
    public void glVertexAttribPointer(int index, int size, int type, boolean normalized, int stride, int offset) {
        current().glVertexAttribPointer(index, size, type, normalized, stride, offset);
    }

    @Override
    public void glViewport(int x, int y, int width, int height) {
        current().glViewport(x, y, width, height);
    }
}
