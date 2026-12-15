package io.github.hardwarebenchmark.java.desktop.gpu;

import io.github.hardwarebenchmark.java.gpu.GlBackend;

import org.lwjgl.opengl.GL11C;
import org.lwjgl.opengl.GL13C;
import org.lwjgl.opengl.GL15C;
import org.lwjgl.opengl.GL20C;
import org.lwjgl.opengl.GL30C;
import org.lwjgl.opengl.GL31C;
import org.lwjgl.opengl.GL32C;
import org.lwjgl.opengl.GL40C;
import org.lwjgl.opengl.GL42C;
import org.lwjgl.opengl.GL43C;
import org.lwjgl.system.MemoryUtil;

import java.nio.Buffer;
import java.util.Arrays;

/**
 * Desktop OpenGL (core profile) through LWJGL's GL11C-GL43C bindings (EGL, WGL and CGL contexts). Generated from {@link GlBackend}:
 * Android-style array + offset arguments are passed to LWJGL's array overloads, buffers by address. Calls use the
 * capabilities of the context current on the calling thread.
 */
public final class LwjglGlBackend implements GlBackend {
    @Override
    public void glActiveTexture(int texture) {
        GL13C.glActiveTexture(texture);
    }

    @Override
    public void glAttachShader(int program, int shader) {
        GL20C.glAttachShader(program, shader);
    }

    @Override
    public void glBindBuffer(int target, int buffer) {
        GL15C.glBindBuffer(target, buffer);
    }

    @Override
    public void glBindBufferBase(int target, int index, int buffer) {
        GL30C.glBindBufferBase(target, index, buffer);
    }

    @Override
    public void glBindBufferRange(int target, int index, int buffer, int offset, int size) {
        GL30C.glBindBufferRange(target, index, buffer, offset, size);
    }

    @Override
    public void glBindFramebuffer(int target, int framebuffer) {
        GL30C.glBindFramebuffer(target, framebuffer);
    }

    @Override
    public void glBindRenderbuffer(int target, int renderbuffer) {
        GL30C.glBindRenderbuffer(target, renderbuffer);
    }

    @Override
    public void glBindTexture(int target, int texture) {
        GL11C.glBindTexture(target, texture);
    }

    @Override
    public void glBindVertexArray(int array) {
        GL30C.glBindVertexArray(array);
    }

    @Override
    public void glBlendFunc(int sfactor, int dfactor) {
        GL11C.glBlendFunc(sfactor, dfactor);
    }

    @Override
    public void glBufferData(int target, int size, Buffer data, int usage) {
        GL15C.nglBufferData(target, (long) size, address(data), usage);
    }

    @Override
    public void glBufferSubData(int target, int offset, int size, Buffer data) {
        GL15C.nglBufferSubData(target, (long) offset, (long) size, address(data));
    }

    @Override
    public int glCheckFramebufferStatus(int target) {
        return GL30C.glCheckFramebufferStatus(target);
    }

    @Override
    public void glClear(int mask) {
        GL11C.glClear(mask);
    }

    @Override
    public void glClearColor(float red, float green, float blue, float alpha) {
        GL11C.glClearColor(red, green, blue, alpha);
    }

    @Override
    public int glClientWaitSync(long sync, int flags, long timeout) {
        return GL32C.glClientWaitSync(sync, flags, timeout);
    }

    @Override
    public void glCompileShader(int shader) {
        GL20C.glCompileShader(shader);
    }

    @Override
    public int glCreateProgram() {
        return GL20C.glCreateProgram();
    }

    @Override
    public int glCreateShader(int type) {
        return GL20C.glCreateShader(type);
    }

    @Override
    public void glCullFace(int mode) {
        GL11C.glCullFace(mode);
    }

    @Override
    public void glDeleteBuffers(int n, int[] buffers, int offset) {
        GL15C.glDeleteBuffers(offset == 0 && buffers.length == n ? buffers : Arrays.copyOfRange(buffers, offset, offset + n));
    }

    @Override
    public void glDeleteFramebuffers(int n, int[] framebuffers, int offset) {
        GL30C.glDeleteFramebuffers(offset == 0 && framebuffers.length == n ? framebuffers : Arrays.copyOfRange(framebuffers, offset, offset + n));
    }

    @Override
    public void glDeleteProgram(int program) {
        GL20C.glDeleteProgram(program);
    }

    @Override
    public void glDeleteRenderbuffers(int n, int[] renderbuffers, int offset) {
        GL30C.glDeleteRenderbuffers(offset == 0 && renderbuffers.length == n ? renderbuffers : Arrays.copyOfRange(renderbuffers, offset, offset + n));
    }

    @Override
    public void glDeleteShader(int shader) {
        GL20C.glDeleteShader(shader);
    }

    @Override
    public void glDeleteSync(long sync) {
        GL32C.glDeleteSync(sync);
    }

    @Override
    public void glDeleteTextures(int n, int[] textures, int offset) {
        GL11C.glDeleteTextures(offset == 0 && textures.length == n ? textures : Arrays.copyOfRange(textures, offset, offset + n));
    }

    @Override
    public void glDeleteVertexArrays(int n, int[] arrays, int offset) {
        GL30C.glDeleteVertexArrays(offset == 0 && arrays.length == n ? arrays : Arrays.copyOfRange(arrays, offset, offset + n));
    }

    @Override
    public void glDepthFunc(int func) {
        GL11C.glDepthFunc(func);
    }

    @Override
    public void glDisable(int cap) {
        GL11C.glDisable(cap);
    }

    @Override
    public void glDispatchCompute(int groupsX, int groupsY, int groupsZ) {
        GL43C.glDispatchCompute(groupsX, groupsY, groupsZ);
    }

    @Override
    public void glDrawArrays(int mode, int first, int count) {
        GL11C.glDrawArrays(mode, first, count);
    }

    @Override
    public void glDrawArraysInstanced(int mode, int first, int count, int instancecount) {
        GL31C.glDrawArraysInstanced(mode, first, count, instancecount);
    }

    @Override
    public void glDrawBuffers(int n, int[] bufs, int offset) {
        GL20C.glDrawBuffers(offset == 0 && bufs.length == n ? bufs : Arrays.copyOfRange(bufs, offset, offset + n));
    }

    @Override
    public void glDrawElementsInstanced(int mode, int count, int type, int offset, int instancecount) {
        GL31C.glDrawElementsInstanced(mode, count, type, offset, instancecount);
    }

    @Override
    public void glEnable(int cap) {
        GL11C.glEnable(cap);
    }

    @Override
    public void glEnableVertexAttribArray(int index) {
        GL20C.glEnableVertexAttribArray(index);
    }

    @Override
    public long glFenceSync(int condition, int flags) {
        return GL32C.glFenceSync(condition, flags);
    }

    @Override
    public void glFinish() {
        GL11C.glFinish();
    }

    @Override
    public void glFlush() {
        GL11C.glFlush();
    }

    @Override
    public void glFramebufferRenderbuffer(int target, int attachment, int renderbuffertarget, int renderbuffer) {
        GL30C.glFramebufferRenderbuffer(target, attachment, renderbuffertarget, renderbuffer);
    }

    @Override
    public void glFramebufferTexture2D(int target, int attachment, int textarget, int texture, int level) {
        GL30C.glFramebufferTexture2D(target, attachment, textarget, texture, level);
    }

    @Override
    public void glFrontFace(int mode) {
        GL11C.glFrontFace(mode);
    }

    @Override
    public void glGenBuffers(int n, int[] buffers, int offset) {
        if (offset == 0 && buffers.length == n) {
            GL15C.glGenBuffers(buffers);
        } else {
            int[] names = new int[n];
            GL15C.glGenBuffers(names);
            System.arraycopy(names, 0, buffers, offset, n);
        }
    }

    @Override
    public void glGenFramebuffers(int n, int[] framebuffers, int offset) {
        if (offset == 0 && framebuffers.length == n) {
            GL30C.glGenFramebuffers(framebuffers);
        } else {
            int[] names = new int[n];
            GL30C.glGenFramebuffers(names);
            System.arraycopy(names, 0, framebuffers, offset, n);
        }
    }

    @Override
    public void glGenRenderbuffers(int n, int[] renderbuffers, int offset) {
        if (offset == 0 && renderbuffers.length == n) {
            GL30C.glGenRenderbuffers(renderbuffers);
        } else {
            int[] names = new int[n];
            GL30C.glGenRenderbuffers(names);
            System.arraycopy(names, 0, renderbuffers, offset, n);
        }
    }

    @Override
    public void glGenTextures(int n, int[] textures, int offset) {
        if (offset == 0 && textures.length == n) {
            GL11C.glGenTextures(textures);
        } else {
            int[] names = new int[n];
            GL11C.glGenTextures(names);
            System.arraycopy(names, 0, textures, offset, n);
        }
    }

    @Override
    public void glGenVertexArrays(int n, int[] arrays, int offset) {
        if (offset == 0 && arrays.length == n) {
            GL30C.glGenVertexArrays(arrays);
        } else {
            int[] names = new int[n];
            GL30C.glGenVertexArrays(names);
            System.arraycopy(names, 0, arrays, offset, n);
        }
    }

    @Override
    public void glGenerateMipmap(int target) {
        GL30C.glGenerateMipmap(target);
    }

    @Override
    public int glGetError() {
        return GL11C.glGetError();
    }

    @Override
    public void glGetInteger64v(int pname, long[] params, int offset) {
        if (offset == 0) {
            GL32C.glGetInteger64v(pname, params);
        } else {
            long[] value = new long[params.length - offset];
            GL32C.glGetInteger64v(pname, value);
            System.arraycopy(value, 0, params, offset, value.length);
        }
    }

    @Override
    public void glGetIntegerv(int pname, int[] params, int offset) {
        if (offset == 0) {
            GL11C.glGetIntegerv(pname, params);
        } else {
            int[] value = new int[params.length - offset];
            GL11C.glGetIntegerv(pname, value);
            System.arraycopy(value, 0, params, offset, value.length);
        }
    }

    @Override
    public String glGetProgramInfoLog(int program) {
        return GL20C.glGetProgramInfoLog(program);
    }

    @Override
    public void glGetProgramiv(int program, int pname, int[] params, int offset) {
        if (offset == 0) {
            GL20C.glGetProgramiv(program, pname, params);
        } else {
            int[] value = new int[params.length - offset];
            GL20C.glGetProgramiv(program, pname, value);
            System.arraycopy(value, 0, params, offset, value.length);
        }
    }

    @Override
    public String glGetShaderInfoLog(int shader) {
        return GL20C.glGetShaderInfoLog(shader);
    }

    @Override
    public void glGetShaderiv(int shader, int pname, int[] params, int offset) {
        if (offset == 0) {
            GL20C.glGetShaderiv(shader, pname, params);
        } else {
            int[] value = new int[params.length - offset];
            GL20C.glGetShaderiv(shader, pname, value);
            System.arraycopy(value, 0, params, offset, value.length);
        }
    }

    @Override
    public String glGetString(int name) {
        return GL11C.glGetString(name);
    }

    @Override
    public String glGetStringi(int name, int index) {
        return GL30C.glGetStringi(name, index);
    }

    @Override
    public int glGetUniformLocation(int program, String name) {
        return GL20C.glGetUniformLocation(program, name);
    }

    @Override
    public void glLinkProgram(int program) {
        GL20C.glLinkProgram(program);
    }

    @Override
    public Buffer glMapBufferRange(int target, int offset, int length, int access) {
        return GL30C.glMapBufferRange(target, offset, length, access);
    }

    @Override
    public void glMemoryBarrier(int barriers) {
        GL42C.glMemoryBarrier(barriers);
    }

    @Override
    public void glPatchParameteri(int pname, int value) {
        GL40C.glPatchParameteri(pname, value);
    }

    @Override
    public void glPixelStorei(int pname, int param) {
        GL11C.glPixelStorei(pname, param);
    }

    @Override
    public void glPolygonOffset(float factor, float units) {
        GL11C.glPolygonOffset(factor, units);
    }

    @Override
    public void glReadBuffer(int src) {
        GL11C.glReadBuffer(src);
    }

    @Override
    public void glReadPixels(int x, int y, int width, int height, int format, int type, Buffer pixels) {
        GL11C.nglReadPixels(x, y, width, height, format, type, address(pixels));
    }

    @Override
    public void glRenderbufferStorage(int target, int internalformat, int width, int height) {
        GL30C.glRenderbufferStorage(target, internalformat, width, height);
    }

    @Override
    public void glShaderSource(int shader, String source) {
        GL20C.glShaderSource(shader, source);
    }

    @Override
    public void glTexImage2D(int target, int level, int internalformat, int width, int height, int border, int format, int type, Buffer pixels) {
        GL11C.nglTexImage2D(target, level, internalformat, width, height, border, format, type, address(pixels));
    }

    @Override
    public void glTexParameteri(int target, int pname, int param) {
        GL11C.glTexParameteri(target, pname, param);
    }

    @Override
    public void glUniform1f(int location, float v0) {
        GL20C.glUniform1f(location, v0);
    }

    @Override
    public void glUniform1i(int location, int v0) {
        GL20C.glUniform1i(location, v0);
    }

    @Override
    public void glUniform1ui(int location, int v0) {
        GL30C.glUniform1ui(location, v0);
    }

    @Override
    public void glUniform2f(int location, float v0, float v1) {
        GL20C.glUniform2f(location, v0, v1);
    }

    @Override
    public void glUniform3f(int location, float v0, float v1, float v2) {
        GL20C.glUniform3f(location, v0, v1, v2);
    }

    @Override
    public void glUniform4fv(int location, int count, float[] value, int offset) {
        int length = count * 4;
        GL20C.glUniform4fv(location, offset == 0 && value.length == length ? value : Arrays.copyOfRange(value, offset, offset + length));
    }

    @Override
    public void glUniformMatrix4fv(int location, int count, boolean transpose, float[] value, int offset) {
        int length = count * 16;
        GL20C.glUniformMatrix4fv(location, transpose, offset == 0 && value.length == length ? value : Arrays.copyOfRange(value, offset, offset + length));
    }

    @Override
    public boolean glUnmapBuffer(int target) {
        return GL15C.glUnmapBuffer(target);
    }

    @Override
    public void glUseProgram(int program) {
        GL20C.glUseProgram(program);
    }

    @Override
    public void glVertexAttribPointer(int index, int size, int type, boolean normalized, int stride, int offset) {
        GL20C.glVertexAttribPointer(index, size, type, normalized, stride, offset);
    }

    @Override
    public void glViewport(int x, int y, int width, int height) {
        GL11C.glViewport(x, y, width, height);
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
