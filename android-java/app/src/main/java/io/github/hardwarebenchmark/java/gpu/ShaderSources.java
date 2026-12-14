package io.github.hardwarebenchmark.java.gpu;

import android.content.res.AssetManager;

import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.nio.charset.StandardCharsets;
import java.util.Map;
import java.util.concurrent.ConcurrentHashMap;

/**
 * The .NET engine's shader sources (copied into the APK assets as shaders/*.glsl by the build), written once for
 * OpenGL and OpenGL ES: the loader prepends the #version line, the GLSL ES precision statements and common.glsl.
 */
public final class ShaderSources {
    /** Reads one shader file by name (for example "sprites.vert.glsl"). */
    public interface Loader {
        String load(String fileName) throws IOException;
    }

    /** GLSL feature level of a program: GLSL ES 3.00, 3.20 (tessellation) or 3.10 (compute). */
    enum Level {
        BASE,
        TESSELLATION,
        COMPUTE
    }

    private static final Map<String, String> CACHE = new ConcurrentHashMap<>();
    private static volatile Loader loader;

    private ShaderSources() {
    }

    public static void install(Loader value) {
        loader = value;
        CACHE.clear();
    }

    public static void installAssets(AssetManager assets) {
        install(name -> {
            try (InputStream stream = assets.open("shaders/" + name)) {
                return readUtf8(stream);
            }
        });
    }

    static String get(String fileName) {
        String cached = CACHE.get(fileName);
        if (cached != null) {
            return cached;
        }
        Loader current = loader;
        if (current == null) {
            throw new IllegalStateException("The shader sources are not installed.");
        }
        try {
            String source = current.load(fileName);
            CACHE.put(fileName, source);
            return source;
        } catch (IOException e) {
            throw new IllegalStateException("Shader '" + fileName + "' is missing.", e);
        }
    }

    static String header(Level level) {
        String version;
        switch (level) {
            case TESSELLATION:
                version = "#version 320 es\n";
                break;
            case COMPUTE:
                version = "#version 310 es\n";
                break;
            default:
                version = "#version 300 es\n";
                break;
        }
        return version + "#define HB_GLES 1\nprecision highp float;\nprecision highp int;\nprecision highp sampler2D;\nprecision highp sampler2DShadow;\n";
    }

    /** Complete source of one stage: header, common.glsl, then the stage's file(s) ("a.glsl+b.glsl"). */
    static String stage(Level level, String file) {
        StringBuilder source = new StringBuilder(header(level)).append(get("common.glsl")).append("\n#line 1\n");
        for (String part : file.split("\\+")) {
            source.append(get(part)).append('\n');
        }
        return source.toString();
    }

    static String readUtf8(InputStream stream) throws IOException {
        ByteArrayOutputStream bytes = new ByteArrayOutputStream();
        byte[] buffer = new byte[8192];
        int read;
        while ((read = stream.read(buffer)) > 0) {
            bytes.write(buffer, 0, read);
        }
        String text = new String(bytes.toByteArray(), StandardCharsets.UTF_8);
        // A UTF-8 byte order mark would be a syntax error for the GLSL compiler (.NET's StreamReader drops it).
        return text.startsWith("\uFEFF") ? text.substring(1) : text;
    }
}
