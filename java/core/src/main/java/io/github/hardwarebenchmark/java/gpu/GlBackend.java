package io.github.hardwarebenchmark.java.gpu;

import java.nio.Buffer;

/**
 * The OpenGL / OpenGL ES functions the GPU workloads call, with the signatures of Android's GLES classes (arrays with
 * an offset, int offsets into bound buffers). Each platform implements it once: Android's GLES20-32, LWJGL on the
 * desktop. Calls are made on the thread whose context is current.
 */
public interface GlBackend {
    void glActiveTexture(int texture);

    void glAttachShader(int program, int shader);

    void glBindBuffer(int target, int buffer);

    void glBindBufferBase(int target, int index, int buffer);

    void glBindBufferRange(int target, int index, int buffer, int offset, int size);

    void glBindFramebuffer(int target, int framebuffer);

    void glBindRenderbuffer(int target, int renderbuffer);

    void glBindTexture(int target, int texture);

    void glBindVertexArray(int array);

    void glBlendFunc(int sfactor, int dfactor);

    void glBufferData(int target, int size, Buffer data, int usage);

    void glBufferSubData(int target, int offset, int size, Buffer data);

    int glCheckFramebufferStatus(int target);

    void glClear(int mask);

    void glClearColor(float red, float green, float blue, float alpha);

    int glClientWaitSync(long sync, int flags, long timeout);

    void glCompileShader(int shader);

    int glCreateProgram();

    int glCreateShader(int type);

    void glCullFace(int mode);

    void glDeleteBuffers(int n, int[] buffers, int offset);

    void glDeleteFramebuffers(int n, int[] framebuffers, int offset);

    void glDeleteProgram(int program);

    void glDeleteRenderbuffers(int n, int[] renderbuffers, int offset);

    void glDeleteShader(int shader);

    void glDeleteSync(long sync);

    void glDeleteTextures(int n, int[] textures, int offset);

    void glDeleteVertexArrays(int n, int[] arrays, int offset);

    void glDepthFunc(int func);

    void glDisable(int cap);

    void glDispatchCompute(int groupsX, int groupsY, int groupsZ);

    void glDrawArrays(int mode, int first, int count);

    void glDrawArraysInstanced(int mode, int first, int count, int instancecount);

    void glDrawBuffers(int n, int[] bufs, int offset);

    void glDrawElementsInstanced(int mode, int count, int type, int offset, int instancecount);

    void glEnable(int cap);

    void glEnableVertexAttribArray(int index);

    long glFenceSync(int condition, int flags);

    void glFinish();

    void glFlush();

    void glFramebufferRenderbuffer(int target, int attachment, int renderbuffertarget, int renderbuffer);

    void glFramebufferTexture2D(int target, int attachment, int textarget, int texture, int level);

    void glFrontFace(int mode);

    void glGenBuffers(int n, int[] buffers, int offset);

    void glGenFramebuffers(int n, int[] framebuffers, int offset);

    void glGenRenderbuffers(int n, int[] renderbuffers, int offset);

    void glGenTextures(int n, int[] textures, int offset);

    void glGenVertexArrays(int n, int[] arrays, int offset);

    void glGenerateMipmap(int target);

    int glGetError();

    void glGetInteger64v(int pname, long[] params, int offset);

    void glGetIntegerv(int pname, int[] params, int offset);

    String glGetProgramInfoLog(int program);

    void glGetProgramiv(int program, int pname, int[] params, int offset);

    String glGetShaderInfoLog(int shader);

    void glGetShaderiv(int shader, int pname, int[] params, int offset);

    String glGetString(int name);

    String glGetStringi(int name, int index);

    int glGetUniformLocation(int program, String name);

    void glLinkProgram(int program);

    Buffer glMapBufferRange(int target, int offset, int length, int access);

    void glMemoryBarrier(int barriers);

    void glPatchParameteri(int pname, int value);

    void glPixelStorei(int pname, int param);

    void glPolygonOffset(float factor, float units);

    void glReadBuffer(int src);

    void glReadPixels(int x, int y, int width, int height, int format, int type, Buffer pixels);

    void glRenderbufferStorage(int target, int internalformat, int width, int height);

    void glShaderSource(int shader, String source);

    void glTexImage2D(int target, int level, int internalformat, int width, int height, int border, int format, int type, Buffer pixels);

    void glTexParameteri(int target, int pname, int param);

    void glUniform1f(int location, float v0);

    void glUniform1i(int location, int v0);

    void glUniform1ui(int location, int v0);

    void glUniform2f(int location, float v0, float v1);

    void glUniform3f(int location, float v0, float v1, float v2);

    void glUniform4fv(int location, int count, float[] value, int offset);

    void glUniformMatrix4fv(int location, int count, boolean transpose, float[] value, int offset);

    boolean glUnmapBuffer(int target);

    void glUseProgram(int program);

    void glVertexAttribPointer(int index, int size, int type, boolean normalized, int stride, int offset);

    void glViewport(int x, int y, int width, int height);
}
