package io.github.hardwarebenchmark.java.desktop.gpu;

import io.github.hardwarebenchmark.java.gpu.GlBackend;

import org.lwjgl.opengles.GLES20;
import org.lwjgl.opengles.GLES30;
import org.lwjgl.opengles.GLES31;
import org.lwjgl.opengles.GLES32;
import org.lwjgl.system.MemoryUtil;

import java.nio.Buffer;
import java.util.Arrays;

/**
 * OpenGL ES through LWJGL's GLES20-32 bindings (EGL contexts with the OpenGL ES API). Generated from {@link GlBackend}:
 * Android-style array + offset arguments are passed to LWJGL's array overloads, buffers by address. Calls use the
 * capabilities of the context current on the calling thread.
 */
public final class LwjglGlesBackend implements GlBackend {
    @Override
    public void glActiveTexture(int texture) {
        GLES20.glActiveTexture(texture);
    }

    @Override
    public void glAttachShader(int program, int shader) {
        GLES20.glAttachShader(program, shader);
    }

    @Override
    public void glBindBuffer(int target, int buffer) {
        GLES20.glBindBuffer(target, buffer);
    }

    @Override
    public void glBindBufferBase(int target, int index, int buffer) {
        GLES30.glBindBufferBase(target, index, buffer);
    }

    @Override
    public void glBindBufferRange(int target, int index, int buffer, int offset, int size) {
        GLES30.glBindBufferRange(target, index, buffer, offset, size);
    }

    @Override
    public void glBindFramebuffer(int target, int framebuffer) {
        GLES20.glBindFramebuffer(target, framebuffer);
    }

    @Override
    public void glBindRenderbuffer(int target, int renderbuffer) {
        GLES20.glBindRenderbuffer(target, renderbuffer);
    }

    @Override
    public void glBindTexture(int target, int texture) {
        GLES20.glBindTexture(target, texture);
    }

    @Override
    public void glBindVertexArray(int array) {
        GLES30.glBindVertexArray(array);
    }

    @Override
    public void glBlendFunc(int sfactor, int dfactor) {
        GLES20.glBlendFunc(sfactor, dfactor);
    }

    @Override
    public void glBufferData(int target, int size, Buffer data, int usage) {
        GLES20.nglBufferData(target, (long) size, address(data), usage);
    }

    @Override
    public void glBufferSubData(int target, int offset, int size, Buffer data) {
        GLES20.nglBufferSubData(target, (long) offset, (long) size, address(data));
    }

    @Override
    public int glCheckFramebufferStatus(int target) {
        return GLES20.glCheckFramebufferStatus(target);
    }

    @Override
    public void glClear(int mask) {
        GLES20.glClear(mask);
    }

    @Override
    public void glClearColor(float red, float green, float blue, float alpha) {
        GLES20.glClearColor(red, green, blue, alpha);
    }

    @Override
    public int glClientWaitSync(long sync, int flags, long timeout) {
        return GLES30.glClientWaitSync(sync, flags, timeout);
    }

    @Override
    public void glCompileShader(int shader) {
        GLES20.glCompileShader(shader);
    }

    @Override
    public int glCreateProgram() {
        return GLES20.glCreateProgram();
    }

    @Override
    public int glCreateShader(int type) {
        return GLES20.glCreateShader(type);
    }

    @Override
    public void glCullFace(int mode) {
        GLES20.glCullFace(mode);
    }

    @Override
    public void glDeleteBuffers(int n, int[] buffers, int offset) {
        GLES20.glDeleteBuffers(offset == 0 && buffers.length == n ? buffers : Arrays.copyOfRange(buffers, offset, offset + n));
    }

    @Override
    public void glDeleteFramebuffers(int n, int[] framebuffers, int offset) {
        GLES20.glDeleteFramebuffers(offset == 0 && framebuffers.length == n ? framebuffers : Arrays.copyOfRange(framebuffers, offset, offset + n));
    }

    @Override
    public void glDeleteProgram(int program) {
        GLES20.glDeleteProgram(program);
    }

    @Override
    public void glDeleteRenderbuffers(int n, int[] renderbuffers, int offset) {
        GLES20.glDeleteRenderbuffers(offset == 0 && renderbuffers.length == n ? renderbuffers : Arrays.copyOfRange(renderbuffers, offset, offset + n));
    }

    @Override
    public void glDeleteShader(int shader) {
        GLES20.glDeleteShader(shader);
    }

    @Override
    public void glDeleteSync(long sync) {
        GLES30.glDeleteSync(sync);
    }

    @Override
    public void glDeleteTextures(int n, int[] textures, int offset) {
        GLES20.glDeleteTextures(offset == 0 && textures.length == n ? textures : Arrays.copyOfRange(textures, offset, offset + n));
    }

    @Override
    public void glDeleteVertexArrays(int n, int[] arrays, int offset) {
        GLES30.glDeleteVertexArrays(offset == 0 && arrays.length == n ? arrays : Arrays.copyOfRange(arrays, offset, offset + n));
    }

    @Override
    public void glDepthFunc(int func) {
        GLES20.glDepthFunc(func);
    }

    @Override
    public void glDisable(int cap) {
        GLES20.glDisable(cap);
    }

    @Override
    public void glDispatchCompute(int groupsX, int groupsY, int groupsZ) {
        GLES31.glDispatchCompute(groupsX, groupsY, groupsZ);
    }

    @Override
    public void glDrawArrays(int mode, int first, int count) {
        GLES20.glDrawArrays(mode, first, count);
    }

    @Override
    public void glDrawArraysInstanced(int mode, int first, int count, int instancecount) {
        GLES30.glDrawArraysInstanced(mode, first, count, instancecount);
    }

    @Override
    public void glDrawBuffers(int n, int[] bufs, int offset) {
        GLES30.glDrawBuffers(offset == 0 && bufs.length == n ? bufs : Arrays.copyOfRange(bufs, offset, offset + n));
    }

    @Override
    public void glDrawElementsInstanced(int mode, int count, int type, int offset, int instancecount) {
        GLES30.glDrawElementsInstanced(mode, count, type, offset, instancecount);
    }

    @Override
    public void glEnable(int cap) {
        GLES20.glEnable(cap);
    }

    @Override
    public void glEnableVertexAttribArray(int index) {
        GLES20.glEnableVertexAttribArray(index);
    }

    @Override
    public long glFenceSync(int condition, int flags) {
        return GLES30.glFenceSync(condition, flags);
    }

    @Override
    public void glFinish() {
        GLES20.glFinish();
    }

    @Override
    public void glFlush() {
        GLES20.glFlush();
    }

    @Override
    public void glFramebufferRenderbuffer(int target, int attachment, int renderbuffertarget, int renderbuffer) {
        GLES20.glFramebufferRenderbuffer(target, attachment, renderbuffertarget, renderbuffer);
    }

    @Override
    public void glFramebufferTexture2D(int target, int attachment, int textarget, int texture, int level) {
        GLES20.glFramebufferTexture2D(target, attachment, textarget, texture, level);
    }

    @Override
    public void glFrontFace(int mode) {
        GLES20.glFrontFace(mode);
    }

    @Override
    public void glGenBuffers(int n, int[] buffers, int offset) {
        if (offset == 0 && buffers.length == n) {
            GLES20.glGenBuffers(buffers);
        } else {
            int[] names = new int[n];
            GLES20.glGenBuffers(names);
            System.arraycopy(names, 0, buffers, offset, n);
        }
    }

    @Override
    public void glGenFramebuffers(int n, int[] framebuffers, int offset) {
        if (offset == 0 && framebuffers.length == n) {
            GLES20.glGenFramebuffers(framebuffers);
        } else {
            int[] names = new int[n];
            GLES20.glGenFramebuffers(names);
            System.arraycopy(names, 0, framebuffers, offset, n);
        }
    }

    @Override
    public void glGenRenderbuffers(int n, int[] renderbuffers, int offset) {
        if (offset == 0 && renderbuffers.length == n) {
            GLES20.glGenRenderbuffers(renderbuffers);
        } else {
            int[] names = new int[n];
            GLES20.glGenRenderbuffers(names);
            System.arraycopy(names, 0, renderbuffers, offset, n);
        }
    }

    @Override
    public void glGenTextures(int n, int[] textures, int offset) {
        if (offset == 0 && textures.length == n) {
            GLES20.glGenTextures(textures);
        } else {
            int[] names = new int[n];
            GLES20.glGenTextures(names);
            System.arraycopy(names, 0, textures, offset, n);
        }
    }

    @Override
    public void glGenVertexArrays(int n, int[] arrays, int offset) {
        if (offset == 0 && arrays.length == n) {
            GLES30.glGenVertexArrays(arrays);
        } else {
            int[] names = new int[n];
            GLES30.glGenVertexArrays(names);
            System.arraycopy(names, 0, arrays, offset, n);
        }
    }

    @Override
    public void glGenerateMipmap(int target) {
        GLES20.glGenerateMipmap(target);
    }

    @Override
    public int glGetError() {
        return GLES20.glGetError();
    }

    @Override
    public void glGetInteger64v(int pname, long[] params, int offset) {
        if (offset == 0) {
            GLES30.glGetInteger64v(pname, params);
        } else {
            long[] value = new long[params.length - offset];
            GLES30.glGetInteger64v(pname, value);
            System.arraycopy(value, 0, params, offset, value.length);
        }
    }

    @Override
    public void glGetIntegerv(int pname, int[] params, int offset) {
        if (offset == 0) {
            GLES20.glGetIntegerv(pname, params);
        } else {
            int[] value = new int[params.length - offset];
            GLES20.glGetIntegerv(pname, value);
            System.arraycopy(value, 0, params, offset, value.length);
        }
    }

    @Override
    public String glGetProgramInfoLog(int program) {
        return GLES20.glGetProgramInfoLog(program);
    }

    @Override
    public void glGetProgramiv(int program, int pname, int[] params, int offset) {
        if (offset == 0) {
            GLES20.glGetProgramiv(program, pname, params);
        } else {
            int[] value = new int[params.length - offset];
            GLES20.glGetProgramiv(program, pname, value);
            System.arraycopy(value, 0, params, offset, value.length);
        }
    }

    @Override
    public String glGetShaderInfoLog(int shader) {
        return GLES20.glGetShaderInfoLog(shader);
    }

    @Override
    public void glGetShaderiv(int shader, int pname, int[] params, int offset) {
        if (offset == 0) {
            GLES20.glGetShaderiv(shader, pname, params);
        } else {
            int[] value = new int[params.length - offset];
            GLES20.glGetShaderiv(shader, pname, value);
            System.arraycopy(value, 0, params, offset, value.length);
        }
    }

    @Override
    public String glGetString(int name) {
        return GLES20.glGetString(name);
    }

    @Override
    public String glGetStringi(int name, int index) {
        return GLES30.glGetStringi(name, index);
    }

    @Override
    public int glGetUniformLocation(int program, String name) {
        return GLES20.glGetUniformLocation(program, name);
    }

    @Override
    public void glLinkProgram(int program) {
        GLES20.glLinkProgram(program);
    }

    @Override
    public Buffer glMapBufferRange(int target, int offset, int length, int access) {
        return GLES30.glMapBufferRange(target, offset, length, access);
    }

    @Override
    public void glMemoryBarrier(int barriers) {
        GLES31.glMemoryBarrier(barriers);
    }

    @Override
    public void glPatchParameteri(int pname, int value) {
        GLES32.glPatchParameteri(pname, value);
    }

    @Override
    public void glPixelStorei(int pname, int param) {
        GLES20.glPixelStorei(pname, param);
    }

    @Override
    public void glPolygonOffset(float factor, float units) {
        GLES20.glPolygonOffset(factor, units);
    }

    @Override
    public void glReadBuffer(int src) {
        GLES30.glReadBuffer(src);
    }

    @Override
    public void glReadPixels(int x, int y, int width, int height, int format, int type, Buffer pixels) {
        GLES20.nglReadPixels(x, y, width, height, format, type, address(pixels));
    }

    @Override
    public void glRenderbufferStorage(int target, int internalformat, int width, int height) {
        GLES20.glRenderbufferStorage(target, internalformat, width, height);
    }

    @Override
    public void glShaderSource(int shader, String source) {
        GLES20.glShaderSource(shader, source);
    }

    @Override
    public void glTexImage2D(int target, int level, int internalformat, int width, int height, int border, int format, int type, Buffer pixels) {
        GLES20.nglTexImage2D(target, level, internalformat, width, height, border, format, type, address(pixels));
    }

    @Override
    public void glTexParameteri(int target, int pname, int param) {
        GLES20.glTexParameteri(target, pname, param);
    }

    @Override
    public void glUniform1f(int location, float v0) {
        GLES20.glUniform1f(location, v0);
    }

    @Override
    public void glUniform1i(int location, int v0) {
        GLES20.glUniform1i(location, v0);
    }

    @Override
    public void glUniform1ui(int location, int v0) {
        GLES30.glUniform1ui(location, v0);
    }

    @Override
    public void glUniform2f(int location, float v0, float v1) {
        GLES20.glUniform2f(location, v0, v1);
    }

    @Override
    public void glUniform3f(int location, float v0, float v1, float v2) {
        GLES20.glUniform3f(location, v0, v1, v2);
    }

    @Override
    public void glUniform4fv(int location, int count, float[] value, int offset) {
        int length = count * 4;
        GLES20.glUniform4fv(location, offset == 0 && value.length == length ? value : Arrays.copyOfRange(value, offset, offset + length));
    }

    @Override
    public void glUniformMatrix4fv(int location, int count, boolean transpose, float[] value, int offset) {
        int length = count * 16;
        GLES20.glUniformMatrix4fv(location, transpose, offset == 0 && value.length == length ? value : Arrays.copyOfRange(value, offset, offset + length));
    }

    @Override
    public boolean glUnmapBuffer(int target) {
        return GLES30.glUnmapBuffer(target);
    }

    @Override
    public void glUseProgram(int program) {
        GLES20.glUseProgram(program);
    }

    @Override
    public void glVertexAttribPointer(int index, int size, int type, boolean normalized, int stride, int offset) {
        GLES20.glVertexAttribPointer(index, size, type, normalized, stride, offset);
    }

    @Override
    public void glViewport(int x, int y, int width, int height) {
        GLES20.glViewport(x, y, width, height);
    }

    /** Address of a direct buffer at its position (null = 0, as OpenGL expects for "no data"). */
    private static long address(Buffer buffer) {
        if (buffer == null) {
            return 0L;
        }
        if (!buffer.isDirect()) {
            throw new IllegalArgumentException("OpenGL needs a direct buffer.");
        }
        return MemoryUtil.memAddress(buffer);
    }
}
