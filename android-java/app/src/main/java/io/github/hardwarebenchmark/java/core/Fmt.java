package io.github.hardwarebenchmark.java.core;

import java.math.BigDecimal;
import java.math.MathContext;
import java.util.Locale;

/** Invariant formatting for result details (the .NET engine uses the invariant culture). */
public final class Fmt {
    private Fmt() {
    }

    public static String f(double value, int decimals) {
        return String.format(Locale.ROOT, "%." + decimals + "f", value);
    }

    /**
     * Up to 6 significant digits without trailing zeros, like .NET "G6": fixed-point when the decimal exponent is
     * between -5 and 5, otherwise scientific ("1.23457E+06", "1E-05").
     */
    public static String g6(double value) {
        if (Double.isNaN(value)) {
            return "NaN";
        }
        if (Double.isInfinite(value)) {
            return value > 0 ? "Infinity" : "-Infinity";
        }
        if (value == 0) {
            return "0";
        }
        BigDecimal rounded = new BigDecimal(value).round(new MathContext(6)).stripTrailingZeros();
        int exponent = rounded.precision() - rounded.scale() - 1;
        if (exponent > -5 && exponent < 6) {
            return rounded.toPlainString();
        }
        String mantissa = rounded.movePointLeft(exponent).stripTrailingZeros().toPlainString();
        String digits = Integer.toString(Math.abs(exponent));
        return mantissa + "E" + (exponent < 0 ? "-" : "+") + (digits.length() < 2 ? "0" + digits : digits);
    }

    /** Scientific notation with 2 decimals, like .NET "E2" (at least three exponent digits: "1.23E-005"). */
    public static String e2(double value) {
        if (Double.isNaN(value)) {
            return "NaN";
        }
        if (Double.isInfinite(value)) {
            return value > 0 ? "Infinity" : "-Infinity";
        }
        String text = String.format(Locale.ROOT, "%.2E", value);
        int e = text.indexOf('E');
        StringBuilder digits = new StringBuilder(text.substring(e + 2));
        while (digits.length() < 3) {
            digits.insert(0, '0');
        }
        return text.substring(0, e) + "E" + text.charAt(e + 1) + digits;
    }

    /** A fraction as a percentage, like .NET "P1" in the invariant culture ("12.3 %"). */
    public static String percent(double fraction, int decimals) {
        return String.format(Locale.ROOT, "%." + decimals + "f %%", fraction * 100);
    }

    public static String i(long value) {
        return Long.toString(value);
    }

    /** "16MiB" / "4KiB" labels of the storage tests. */
    public static String sizeLabel(long bytes) {
        return bytes >= (1 << 20) ? (bytes >> 20) + "MiB" : (bytes >> 10) + "KiB";
    }

    /** Human-readable size: "512 MiB", "4 KiB". */
    public static String size(long bytes) {
        if (bytes >= (1L << 30) && bytes % (1L << 30) == 0) {
            return (bytes >> 30) + " GiB";
        }
        if (bytes >= (1L << 20)) {
            return (bytes >> 20) + " MiB";
        }
        return (bytes >> 10) + " KiB";
    }
}
