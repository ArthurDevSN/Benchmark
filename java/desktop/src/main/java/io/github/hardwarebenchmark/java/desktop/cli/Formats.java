package io.github.hardwarebenchmark.java.desktop.cli;

import java.math.RoundingMode;
import java.text.DecimalFormat;
import java.text.DecimalFormatSymbols;
import java.util.Locale;

/** Number formats of the .NET CLI ("N" formats of the invariant culture: 1,234.5). */
final class Formats {
    private Formats() {
    }

    /** "N{decimals}": grouping separators, fixed decimals. */
    static String number(double value, int decimals) {
        StringBuilder pattern = new StringBuilder("#,##0");
        if (decimals > 0) {
            pattern.append('.');
            for (int i = 0; i < decimals; i++) {
                pattern.append('0');
            }
        }
        DecimalFormat format = new DecimalFormat(pattern.toString(), DecimalFormatSymbols.getInstance(Locale.ROOT));
        // .NET rounds the exact value half away from zero when it formats.
        format.setRoundingMode(RoundingMode.HALF_UP);
        return format.format(value);
    }

    static String number(double value) {
        return number(value, 0);
    }

    /** 3–4 significant digits. */
    static String measurement(double value) {
        if (Double.isNaN(value) || Double.isInfinite(value)) {
            return "-";
        }
        double magnitude = Math.abs(value);
        int decimals = magnitude >= 1000 ? 0 : magnitude >= 100 ? 1 : magnitude >= 1 ? 2 : 3;
        return number(value, decimals);
    }

    static String bytes(Long bytes) {
        if (bytes == null) {
            return ConsoleUi.UNAVAILABLE;
        }
        String[] units = {"B", "KiB", "MiB", "GiB", "TiB"};
        double value = bytes;
        int unit = 0;
        while (value >= 1024 && unit < units.length - 1) {
            value /= 1024;
            unit++;
        }
        return number(value, value >= 100 || unit == 0 ? 0 : 1) + " " + units[unit];
    }

    /** "m:ss", or "h:mm:ss" from one hour. */
    static String duration(double seconds) {
        long total = (long) Math.max(0, Math.floor(seconds));
        long hours = total / 3600;
        long minutes = (total % 3600) / 60;
        long rest = total % 60;
        return hours > 0
                ? String.format(Locale.ROOT, "%d:%02d:%02d", hours, minutes, rest)
                : String.format(Locale.ROOT, "%d:%02d", minutes, rest);
    }

    static String percent(double fraction) {
        return String.format(Locale.ROOT, "%.0f%%", fraction * 100);
    }
}
