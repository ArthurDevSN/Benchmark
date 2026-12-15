package io.github.hardwarebenchmark.java.core;

import java.io.ByteArrayOutputStream;
import java.io.FileNotFoundException;
import java.io.IOException;
import java.io.InputStream;
import java.nio.charset.StandardCharsets;

/**
 * The files every app shares with the .NET engine: shaders ("shaders/sprites.vert.glsl"), scoring references
 * ("scoring/hbs-1.references.json") and translations ("localization/Strings.en.json"). The build copies them from the
 * .NET sources into the core library's resources; an app may install another opener (for example its bundle).
 */
public final class SharedResources {
    private static final String ROOT = "/io/github/hardwarebenchmark/java/shared/";

    /** Opens one shared file by its relative path. */
    public interface Opener {
        InputStream open(String path) throws IOException;
    }

    private static volatile Opener opener = SharedResources::openClasspath;

    private SharedResources() {
    }

    public static void install(Opener value) {
        opener = value == null ? SharedResources::openClasspath : value;
    }

    public static InputStream open(String path) throws IOException {
        return opener.open(path);
    }

    /** The whole file as text (UTF-8, without a byte order mark: .NET's readers drop it too). */
    public static String readText(String path) throws IOException {
        try (InputStream stream = open(path)) {
            return readUtf8(stream);
        }
    }

    public static String readUtf8(InputStream stream) throws IOException {
        ByteArrayOutputStream bytes = new ByteArrayOutputStream();
        byte[] buffer = new byte[8192];
        int read;
        while ((read = stream.read(buffer)) > 0) {
            bytes.write(buffer, 0, read);
        }
        String text = new String(bytes.toByteArray(), StandardCharsets.UTF_8);
        return text.startsWith("\uFEFF") ? text.substring(1) : text;
    }

    private static InputStream openClasspath(String path) throws IOException {
        InputStream stream = SharedResources.class.getResourceAsStream(ROOT + path);
        if (stream == null) {
            throw new FileNotFoundException("The shared file '" + path + "' is missing from the application.");
        }
        return stream;
    }
}
