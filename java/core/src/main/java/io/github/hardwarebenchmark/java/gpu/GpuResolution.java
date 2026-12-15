package io.github.hardwarebenchmark.java.gpu;

/** Offscreen frame size. Part of the comparability key of every GPU scene result. */
public enum GpuResolution {
    Hd720(1280, 720, "720p"),
    FullHd1080(1920, 1080, "1080p"),
    Qhd1440(2560, 1440, "1440p"),
    Uhd4K(3840, 2160, "4K"),
    Uhd8K(7680, 4320, "8K");

    public final int width;
    public final int height;
    public final String label;

    GpuResolution(int width, int height, String label) {
        this.width = width;
        this.height = height;
        this.label = label;
    }

    /** "1080p", "4k", "FullHd1080"... (label or name, any case, as the .NET TryParse), or null. */
    public static GpuResolution parse(String text) {
        if (text != null) {
            for (GpuResolution value : values()) {
                if (value.label.equalsIgnoreCase(text) || value.name().equalsIgnoreCase(text)) {
                    return value;
                }
            }
        }
        return null;
    }
}
