package io.github.hardwarebenchmark.java.ui;

import java.text.NumberFormat;
import java.util.Locale;

/** Display formatting in the user's locale, with the .NET app's rules (3 to 4 significant digits for measurements). */
public final class Format {
    private Format() {
    }

    /** Measured values: 0 decimals from 1000, 1 from 100, 2 from 1, 3 below (the .NET Localizer.Measurement rule). */
    public static String measurement(double value, Locale locale) {
        if (Double.isNaN(value) || Double.isInfinite(value)) {
            return "—";
        }
        double magnitude = Math.abs(value);
        int decimals = magnitude >= 1000 ? 0 : magnitude >= 100 ? 1 : magnitude >= 1 ? 2 : 3;
        return number(value, decimals, locale);
    }

    public static String number(double value, int decimals, Locale locale) {
        if (Double.isNaN(value) || Double.isInfinite(value)) {
            return "—";
        }
        NumberFormat format = NumberFormat.getNumberInstance(locale);
        format.setGroupingUsed(true);
        format.setMinimumFractionDigits(decimals);
        format.setMaximumFractionDigits(decimals);
        return format.format(value);
    }

    /** Elapsed or remaining time: "m:ss", or "h:mm:ss" from one hour. */
    public static String duration(double seconds) {
        long total = Math.max(0, Math.round(seconds));
        long hours = total / 3600;
        long minutes = total % 3600 / 60;
        long secs = total % 60;
        return hours > 0
                ? String.format(Locale.ROOT, "%d:%02d:%02d", hours, minutes, secs)
                : String.format(Locale.ROOT, "%d:%02d", minutes, secs);
    }

    /** Binary sizes: "12 GiB", "512 MiB", "1.50 GiB". */
    public static String bytes(long bytes, Locale locale) {
        String[] units = {"B", "KiB", "MiB", "GiB", "TiB"};
        double value = Math.abs((double) bytes);
        int unit = 0;
        while (value >= 1024 && unit < units.length - 1) {
            value /= 1024;
            unit++;
        }
        int decimals = unit == 0 || value >= 100 || value == Math.floor(value) ? 0 : value >= 10 ? 1 : 2;
        return number(Math.signum((double) bytes) * value, decimals, locale) + " " + units[unit];
    }
}
