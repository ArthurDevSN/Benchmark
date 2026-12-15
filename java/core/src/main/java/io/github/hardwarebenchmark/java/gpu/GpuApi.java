package io.github.hardwarebenchmark.java.gpu;

import java.util.Locale;

/** The graphics API of a context: desktop OpenGL (core profile) or OpenGL ES, as in the .NET engine. */
public enum GpuApi {
    OpenGL,
    OpenGLES;

    public String displayName() {
        return this == OpenGL ? "OpenGL" : "OpenGL ES";
    }

    /**
     * The user option, as the .NET ApiNames.TryParse reads it: "OpenGL"/"gl" and "OpenGL ES"/"gles"/"es", in any case.
     * Null, empty or "auto" returns null (automatic choice).
     *
     * @throws IllegalArgumentException for any other text
     */
    public static GpuApi parse(String text) {
        String value = text == null ? "" : text.trim().replace(" ", "").toLowerCase(Locale.ROOT);
        switch (value) {
            case "":
            case "auto":
                return null;
            case "opengl":
            case "gl":
                return OpenGL;
            case "opengles":
            case "gles":
            case "es":
                return OpenGLES;
            default:
                throw new IllegalArgumentException("Unknown graphics API \"" + text
                        + "\": use OpenGL or OpenGL ES (or leave it empty for automatic selection).");
        }
    }
}
