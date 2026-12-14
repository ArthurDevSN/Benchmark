package io.github.hardwarebenchmark.java.gpu;

import android.opengl.GLES20;
import android.opengl.GLES30;

import java.util.ArrayList;
import java.util.HashMap;
import java.util.List;
import java.util.Map;

/** A linked GLSL ES program with cached uniform locations. */
final class ShaderProgram implements AutoCloseable {
    /** One stage: GL shader type and file ("file.glsl" or "shared.glsl+file.glsl"). */
    static final class Stage {
        final int type;
        final String file;

        Stage(int type, String file) {
            this.type = type;
            this.file = file;
        }
    }

    final int handle;
    private final Map<String, Integer> locations = new HashMap<>();

    private ShaderProgram(int handle) {
        this.handle = handle;
    }

    static Stage stage(int type, String file) {
        return new Stage(type, file);
    }

    /** Compiles and links the stages; common.glsl is included in every stage. */
    static ShaderProgram create(ShaderSources.Level level, Stage... stages) {
        int program = GLES20.glCreateProgram();
        List<Integer> shaders = new ArrayList<>();
        int[] status = new int[1];
        boolean linked = false;
        try {
            for (Stage stage : stages) {
                int shader = GLES20.glCreateShader(stage.type);
                shaders.add(shader);
                GLES20.glShaderSource(shader, ShaderSources.stage(level, stage.file));
                GLES20.glCompileShader(shader);
                GLES20.glGetShaderiv(shader, GLES20.GL_COMPILE_STATUS, status, 0);
                if (status[0] == 0) {
                    throw new GpuWorkloadException("Shader " + stage.file + " does not compile on this driver: "
                            + firstLines(GLES20.glGetShaderInfoLog(shader)));
                }
                GLES20.glAttachShader(program, shader);
            }

            GLES20.glLinkProgram(program);
            GLES20.glGetProgramiv(program, GLES20.GL_LINK_STATUS, status, 0);
            if (status[0] == 0) {
                StringBuilder names = new StringBuilder();
                for (Stage stage : stages) {
                    names.append(names.length() == 0 ? "" : "+").append(stage.file);
                }
                throw new GpuWorkloadException("Program " + names + " does not link: " + firstLines(GLES20.glGetProgramInfoLog(program)));
            }
            linked = true;
            return new ShaderProgram(program);
        } finally {
            if (!linked) {
                GLES20.glDeleteProgram(program);
            }
            for (int shader : shaders) {
                GLES20.glDeleteShader(shader);
            }
        }
    }

    void use() {
        GLES20.glUseProgram(handle);
    }

    int location(String name) {
        Integer cached = locations.get(name);
        if (cached != null) {
            return cached;
        }
        int location = GLES20.glGetUniformLocation(handle, name);
        locations.put(name, location);
        return location;
    }

    void set(String name, int value) {
        GLES20.glUniform1i(location(name), value);
    }

    /** uint uniform: the bits of {@code value}. */
    void setUnsigned(String name, int value) {
        GLES30.glUniform1ui(location(name), value);
    }

    void set(String name, float value) {
        GLES20.glUniform1f(location(name), value);
    }

    void set(String name, float x, float y) {
        GLES20.glUniform2f(location(name), x, y);
    }

    void set(String name, float x, float y, float z) {
        GLES20.glUniform3f(location(name), x, y, z);
    }

    void set3(String name, float[] value) {
        GLES20.glUniform3f(location(name), value[0], value[1], value[2]);
    }

    void setMatrix(String name, float[] value) {
        GLES20.glUniformMatrix4fv(location(name), 1, false, value, 0);
    }

    /** Uploads the first {@code count} vec4 of {@code values}. */
    void setVec4Array(String name, float[] values, int count) {
        if (count > 0) {
            GLES20.glUniform4fv(location(name), count, values, 0);
        }
    }

    @Override
    public void close() {
        GLES20.glDeleteProgram(handle);
    }

    static String firstLines(String log) {
        List<String> lines = new ArrayList<>();
        if (log != null) {
            for (String line : log.split("\n")) {
                String trimmed = line.trim();
                if (!trimmed.isEmpty()) {
                    lines.add(trimmed);
                }
            }
        }
        if (lines.isEmpty()) {
            return "(no log)";
        }
        return String.join(" | ", lines.subList(0, Math.min(4, lines.size())));
    }
}
