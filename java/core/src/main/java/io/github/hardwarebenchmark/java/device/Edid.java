package io.github.hardwarebenchmark.java.device;

import java.nio.charset.StandardCharsets;

/** Minimal EDID 1.x parser: monitor name and preferred (first detailed) timing (the .NET Edid). */
public final class Edid {
    /** What the EDID block tells about a monitor. */
    public static final class Info {
        public final String name;
        public final String manufacturer;
        public final int width;
        public final int height;
        public final Double refreshRateHz;

        Info(String name, String manufacturer, int width, int height, Double refreshRateHz) {
            this.name = name;
            this.manufacturer = manufacturer;
            this.width = width;
            this.height = height;
            this.refreshRateHz = refreshRateHz;
        }
    }

    private static final int[] HEADER = {0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x00};

    private Edid() {
    }

    public static Info parse(byte[] edid) {
        if (edid == null || edid.length < 128) {
            return null;
        }
        for (int i = 0; i < HEADER.length; i++) {
            if ((edid[i] & 0xFF) != HEADER[i]) {
                return null;
            }
        }
        int id = ((edid[8] & 0xFF) << 8) | (edid[9] & 0xFF);
        String manufacturer = new String(new char[] {
            (char) ('A' - 1 + ((id >> 10) & 0x1F)), (char) ('A' - 1 + ((id >> 5) & 0x1F)), (char) ('A' - 1 + (id & 0x1F))});
        String name = null;
        int width = 0;
        int height = 0;
        Double refresh = null;
        for (int offset = 54; offset <= 108; offset += 18) {
            double pixelClock = ((edid[offset] & 0xFF) | ((edid[offset + 1] & 0xFF) << 8)) * 10_000.0;
            if (pixelClock > 0) {
                if (width != 0) {
                    continue;
                }
                int d2 = edid[offset + 2] & 0xFF;
                int d3 = edid[offset + 3] & 0xFF;
                int d4 = edid[offset + 4] & 0xFF;
                int d5 = edid[offset + 5] & 0xFF;
                int d6 = edid[offset + 6] & 0xFF;
                int d7 = edid[offset + 7] & 0xFF;
                int hActive = d2 | ((d4 & 0xF0) << 4);
                int hBlank = d3 | ((d4 & 0x0F) << 8);
                int vActive = d5 | ((d7 & 0xF0) << 4);
                int vBlank = d6 | ((d7 & 0x0F) << 8);
                width = hActive;
                height = vActive;
                double total = (double) (hActive + hBlank) * (vActive + vBlank);
                if (total > 0) {
                    refresh = Math.round(pixelClock / total * 100) / 100.0; // Math.Round(x, 2): ties to even differ only at .xx5
                }
            } else if ((edid[offset + 3] & 0xFF) == 0xFC) {
                int end = offset + 5;
                int limit = offset + 18;
                while (end < limit && edid[end] != 0x0A) {
                    end++;
                }
                name = new String(edid, offset + 5, end - (offset + 5), StandardCharsets.US_ASCII).trim();
            }
        }
        return new Info(name, manufacturer, width, height, refresh);
    }
}
