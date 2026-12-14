package io.github.hardwarebenchmark.java.report;

import java.math.BigDecimal;
import java.math.MathContext;
import java.math.RoundingMode;
import java.util.ArrayList;
import java.util.Collections;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

/**
 * Minimal JSON tree, reader and writer that produce exactly what the .NET application writes with System.Text.Json
 * (camelCase names chosen by the caller, nulls omitted, enums as names, relaxed escaping): the same bytes, so that a
 * report exported by this app passes the integrity check of the .NET app and the other way round.
 *
 * <p>Values are {@link Obj} (ordered object), {@link List} (array), {@link String}, {@link Boolean}, {@link Integer} or
 * {@link Long} (integers), {@link Double} (other numbers) and {@link Enum} (written as its name).
 */
public final class Json {
    private static final MathContext[] PRECISIONS = new MathContext[18];
    private static final MathContext[] CEILINGS = new MathContext[18];
    private static final MathContext[] FLOORS = new MathContext[18];

    static {
        for (int p = 1; p <= 17; p++) {
            PRECISIONS[p] = new MathContext(p, RoundingMode.HALF_EVEN);
            CEILINGS[p] = new MathContext(p, RoundingMode.CEILING);
            FLOORS[p] = new MathContext(p, RoundingMode.FLOOR);
        }
    }

    private Json() {
    }

    /** JSON object that keeps the insertion order and, like the .NET writer, never stores null values. */
    public static final class Obj {
        private final LinkedHashMap<String, Object> map = new LinkedHashMap<>();

        /** Adds the property unless the value is null (JsonIgnoreCondition.WhenWritingNull). */
        public Obj add(String key, Object value) {
            if (value != null) {
                map.put(key, value);
            }
            return this;
        }

        public Object get(String key) {
            return map.get(key);
        }

        public Obj getObj(String key) {
            Object value = map.get(key);
            return value instanceof Obj ? (Obj) value : null;
        }

        public String getString(String key) {
            Object value = map.get(key);
            return value instanceof String ? (String) value : null;
        }

        public Double getDouble(String key) {
            Object value = map.get(key);
            return value instanceof Number ? ((Number) value).doubleValue() : null;
        }

        @SuppressWarnings("unchecked")
        public List<Object> getList(String key) {
            Object value = map.get(key);
            return value instanceof List ? (List<Object>) value : null;
        }

        public boolean has(String key) {
            return map.containsKey(key);
        }

        public Object remove(String key) {
            return map.remove(key);
        }

        public void replace(String key, Object value) {
            map.put(key, value);
        }

        public Map<String, Object> entries() {
            return Collections.unmodifiableMap(map);
        }

        public int size() {
            return map.size();
        }
    }

    // ---------------------------------------------------------------- writing

    /** Indented form, as in exported files (two spaces, "key": value). */
    public static String write(Object value) {
        StringBuilder builder = new StringBuilder(4096);
        writeIndented(builder, value, 0);
        return builder.toString();
    }

    /** Canonical form of the integrity hash: keys sorted ordinally, no whitespace. */
    public static String canonical(Object value) {
        StringBuilder builder = new StringBuilder(4096);
        writeCanonical(builder, value);
        return builder.toString();
    }

    private static void writeIndented(StringBuilder out, Object value, int depth) {
        if (value instanceof Obj) {
            Map<String, Object> map = ((Obj) value).map;
            if (map.isEmpty()) {
                out.append("{}");
                return;
            }
            out.append('{');
            boolean first = true;
            for (Map.Entry<String, Object> entry : map.entrySet()) {
                out.append(first ? "\n" : ",\n");
                first = false;
                indent(out, depth + 1);
                writeString(out, entry.getKey());
                out.append(": ");
                writeIndented(out, entry.getValue(), depth + 1);
            }
            out.append('\n');
            indent(out, depth);
            out.append('}');
        } else if (value instanceof List) {
            List<?> list = (List<?>) value;
            if (list.isEmpty()) {
                out.append("[]");
                return;
            }
            out.append('[');
            boolean first = true;
            for (Object item : list) {
                out.append(first ? "\n" : ",\n");
                first = false;
                indent(out, depth + 1);
                writeIndented(out, item, depth + 1);
            }
            out.append('\n');
            indent(out, depth);
            out.append(']');
        } else {
            writeScalar(out, value);
        }
    }

    private static void writeCanonical(StringBuilder out, Object value) {
        if (value instanceof Obj) {
            List<String> keys = new ArrayList<>(((Obj) value).map.keySet());
            Collections.sort(keys); // String.compareTo compares UTF-16 code units, like StringComparer.Ordinal
            out.append('{');
            boolean first = true;
            for (String key : keys) {
                if (!first) {
                    out.append(',');
                }
                first = false;
                writeString(out, key);
                out.append(':');
                writeCanonical(out, ((Obj) value).map.get(key));
            }
            out.append('}');
        } else if (value instanceof List) {
            out.append('[');
            boolean first = true;
            for (Object item : (List<?>) value) {
                if (!first) {
                    out.append(',');
                }
                first = false;
                writeCanonical(out, item);
            }
            out.append(']');
        } else {
            writeScalar(out, value);
        }
    }

    private static void indent(StringBuilder out, int depth) {
        for (int i = 0; i < depth; i++) {
            out.append("  ");
        }
    }

    private static void writeScalar(StringBuilder out, Object value) {
        if (value == null) {
            out.append("null");
        } else if (value instanceof String) {
            writeString(out, (String) value);
        } else if (value instanceof Boolean) {
            out.append(((Boolean) value) ? "true" : "false");
        } else if (value instanceof Double || value instanceof Float) {
            double number = ((Number) value).doubleValue();
            if (Double.isNaN(number) || Double.isInfinite(number)) {
                // JsonNumberHandling.AllowNamedFloatingPointLiterals
                writeString(out, Double.isNaN(number) ? "NaN" : number > 0 ? "Infinity" : "-Infinity");
            } else {
                out.append(formatDouble(number));
            }
        } else if (value instanceof Number) {
            out.append(((Number) value).longValue());
        } else if (value instanceof Enum) {
            writeString(out, ((Enum<?>) value).name());
        } else {
            throw new IllegalArgumentException("Not a JSON value: " + value.getClass().getName());
        }
    }

    /**
     * String with the escaping of JavaScriptEncoder.UnsafeRelaxedJsonEscaping: quotation mark, backslash, controls
     * (C0, DEL, C1), separators other than the space (no-break space, line and paragraph separators...), private use
     * and unassigned code points, the byte order mark and every surrogate (characters outside the BMP) are escaped;
     * everything else, HTML-sensitive characters included, is written as is.
     */
    static void writeString(StringBuilder out, String text) {
        out.append('"');
        for (int i = 0; i < text.length(); i++) {
            char c = text.charAt(i);
            switch (c) {
                case '"':
                    out.append("\\\"");
                    continue;
                case '\\':
                    out.append("\\\\");
                    continue;
                case '\n':
                    out.append("\\n");
                    continue;
                case '\r':
                    out.append("\\r");
                    continue;
                case '\t':
                    out.append("\\t");
                    continue;
                case '\b':
                    out.append("\\b");
                    continue;
                case '\f':
                    out.append("\\f");
                    continue;
                default:
                    break;
            }
            if (mustEscape(c)) {
                out.append("\\u");
                String hex = Integer.toHexString(c).toUpperCase(java.util.Locale.ROOT);
                for (int pad = hex.length(); pad < 4; pad++) {
                    out.append('0');
                }
                out.append(hex);
            } else {
                out.append(c);
            }
        }
        out.append('"');
    }

    private static boolean mustEscape(char c) {
        if (c < 0x20 || (c >= 0x7F && c <= 0x9F) || Character.isSurrogate(c) || c == 0xFEFF) {
            return true;
        }
        if (c < 0x7F) {
            return false;
        }
        switch (Character.getType(c)) {
            case Character.SPACE_SEPARATOR:
                return c != ' ';
            case Character.LINE_SEPARATOR:
            case Character.PARAGRAPH_SEPARATOR:
            case Character.PRIVATE_USE:
            case Character.UNASSIGNED:
                return true;
            default:
                return false;
        }
    }

    /**
     * The shortest decimal that reads back as the same double (the closest one when several have that length), in
     * the layout of .NET's round-trip format: plain digits while the decimal point is within 17 digits of the first
     * digit and no more than three zeros follow it, otherwise "d.dddE+XX" with at least two exponent digits.
     */
    public static String formatDouble(double value) {
        if (value == 0) {
            return 1 / value < 0 ? "-0" : "0";
        }
        BigDecimal exact = new BigDecimal(value);
        BigDecimal shortest = null;
        for (int p = 1; p <= 17 && shortest == null; p++) {
            BigDecimal nearest = exact.round(PRECISIONS[p]);
            if (readsBack(nearest, value)) {
                shortest = nearest;
                break;
            }
            // Next to a power of two the interval of the double is not symmetric: the other neighbour can still fit.
            BigDecimal other = exact.round(nearest.compareTo(exact) < 0 ? CEILINGS[p] : FLOORS[p]);
            if (other.compareTo(nearest) != 0 && readsBack(other, value)) {
                shortest = other;
            }
        }
        if (shortest == null) {
            shortest = exact.round(PRECISIONS[17]);
        }
        shortest = shortest.stripTrailingZeros();
        String digits = shortest.unscaledValue().abs().toString();
        int pointPosition = digits.length() - shortest.scale(); // value = 0.digits × 10^pointPosition
        StringBuilder out = new StringBuilder(32);
        if (value < 0) {
            out.append('-');
        }
        if (pointPosition > 17 || pointPosition < -3) {
            out.append(digits.charAt(0));
            if (digits.length() > 1) {
                out.append('.').append(digits, 1, digits.length());
            }
            int exponent = pointPosition - 1;
            out.append('E').append(exponent < 0 ? '-' : '+');
            int magnitude = Math.abs(exponent);
            if (magnitude < 10) {
                out.append('0');
            }
            out.append(magnitude);
        } else if (pointPosition <= 0) {
            out.append("0.");
            for (int i = pointPosition; i < 0; i++) {
                out.append('0');
            }
            out.append(digits);
        } else if (pointPosition >= digits.length()) {
            out.append(digits);
            for (int i = digits.length(); i < pointPosition; i++) {
                out.append('0');
            }
        } else {
            out.append(digits, 0, pointPosition).append('.').append(digits, pointPosition, digits.length());
        }
        return out.toString();
    }

    private static boolean readsBack(BigDecimal candidate, double value) {
        return Double.parseDouble(candidate.toString()) == value;
    }

    // ------------------------------------------------------------ date and time

    /** DateTimeOffset in UTC as System.Text.Json writes it: "2026-12-14T10:20:30.123+00:00" (fraction trimmed). */
    public static String formatUtc(long epochMillis) {
        long days = Math.floorDiv(epochMillis, 86_400_000L);
        long millisOfDay = Math.floorMod(epochMillis, 86_400_000L);
        // Civil date from days since 1970-01-01 (proleptic Gregorian calendar).
        long z = days + 719_468;
        long era = Math.floorDiv(z, 146_097);
        long dayOfEra = z - era * 146_097;
        long yearOfEra = (dayOfEra - dayOfEra / 1460 + dayOfEra / 36_524 - dayOfEra / 146_096) / 365;
        long year = yearOfEra + era * 400;
        long dayOfYear = dayOfEra - (365 * yearOfEra + yearOfEra / 4 - yearOfEra / 100);
        long mp = (5 * dayOfYear + 2) / 153;
        long day = dayOfYear - (153 * mp + 2) / 5 + 1;
        long month = mp < 10 ? mp + 3 : mp - 9;
        if (month <= 2) {
            year++;
        }
        StringBuilder out = new StringBuilder(33);
        pad(out, year, 4).append('-');
        pad(out, month, 2).append('-');
        pad(out, day, 2).append('T');
        pad(out, millisOfDay / 3_600_000, 2).append(':');
        pad(out, millisOfDay / 60_000 % 60, 2).append(':');
        pad(out, millisOfDay / 1000 % 60, 2);
        long millis = millisOfDay % 1000;
        if (millis != 0) {
            String fraction = String.valueOf(1000 + millis).substring(1);
            int end = fraction.length();
            while (fraction.charAt(end - 1) == '0') {
                end--;
            }
            out.append('.').append(fraction, 0, end);
        }
        return out.append("+00:00").toString();
    }

    /** TimeSpan in the constant ("c") format: "[-][d.]hh:mm:ss[.fffffff]", from 100 ns ticks. */
    public static String formatTimeSpan(long ticks) {
        StringBuilder out = new StringBuilder(26);
        if (ticks < 0) {
            out.append('-');
            ticks = -ticks;
        }
        long totalSeconds = ticks / 10_000_000L;
        long fraction = ticks % 10_000_000L;
        long days = totalSeconds / 86_400;
        if (days > 0) {
            out.append(days).append('.');
        }
        pad(out, totalSeconds / 3600 % 24, 2).append(':');
        pad(out, totalSeconds / 60 % 60, 2).append(':');
        pad(out, totalSeconds % 60, 2);
        if (fraction != 0) {
            out.append('.');
            pad(out, fraction, 7);
        }
        return out.toString();
    }

    /** Ticks of TimeSpan.FromSeconds(double): the product truncated toward zero, as .NET does. */
    public static long ticksFromSeconds(double seconds) {
        return (long) (seconds * 1e7);
    }

    private static StringBuilder pad(StringBuilder out, long value, int width) {
        String text = Long.toString(value);
        for (int i = text.length(); i < width; i++) {
            out.append('0');
        }
        return out.append(text);
    }

    // ---------------------------------------------------------------- reading

    /** Parses a JSON document (comments and trailing commas are not accepted). Numbers are returned as Double. */
    public static Object parse(String text) {
        Reader reader = new Reader(text);
        reader.skipWhitespace();
        Object value = reader.readValue();
        reader.skipWhitespace();
        if (reader.position < text.length()) {
            throw reader.error("Unexpected content after the JSON value");
        }
        return value;
    }

    private static final class Reader {
        private final String text;
        private int position;

        Reader(String text) {
            this.text = text;
            // A UTF-8 byte order mark decoded as U+FEFF.
            this.position = text.startsWith("\uFEFF") ? 1 : 0;
        }

        Object readValue() {
            if (position >= text.length()) {
                throw error("Unexpected end of the document");
            }
            char c = text.charAt(position);
            switch (c) {
                case '{':
                    return readObject();
                case '[':
                    return readArray();
                case '"':
                    return readString();
                case 't':
                    expect("true");
                    return Boolean.TRUE;
                case 'f':
                    expect("false");
                    return Boolean.FALSE;
                case 'n':
                    expect("null");
                    return null;
                default:
                    if (c == '-' || (c >= '0' && c <= '9')) {
                        return readNumber();
                    }
                    throw error("Unexpected character '" + c + "'");
            }
        }

        private Obj readObject() {
            Obj obj = new Obj();
            position++;
            skipWhitespace();
            if (peek() == '}') {
                position++;
                return obj;
            }
            while (true) {
                skipWhitespace();
                if (peek() != '"') {
                    throw error("Expected a property name");
                }
                String key = readString();
                skipWhitespace();
                if (peek() != ':') {
                    throw error("Expected ':'");
                }
                position++;
                skipWhitespace();
                Object value = readValue();
                obj.map.put(key, value);
                skipWhitespace();
                char c = peek();
                position++;
                if (c == '}') {
                    return obj;
                }
                if (c != ',') {
                    throw error("Expected ',' or '}'");
                }
            }
        }

        private List<Object> readArray() {
            List<Object> list = new ArrayList<>();
            position++;
            skipWhitespace();
            if (peek() == ']') {
                position++;
                return list;
            }
            while (true) {
                skipWhitespace();
                list.add(readValue());
                skipWhitespace();
                char c = peek();
                position++;
                if (c == ']') {
                    return list;
                }
                if (c != ',') {
                    throw error("Expected ',' or ']'");
                }
            }
        }

        private String readString() {
            position++;
            StringBuilder out = new StringBuilder();
            while (true) {
                if (position >= text.length()) {
                    throw error("Unterminated string");
                }
                char c = text.charAt(position++);
                if (c == '"') {
                    return out.toString();
                }
                if (c != '\\') {
                    out.append(c);
                    continue;
                }
                if (position >= text.length()) {
                    throw error("Unterminated escape");
                }
                char e = text.charAt(position++);
                switch (e) {
                    case '"':
                    case '\\':
                    case '/':
                        out.append(e);
                        break;
                    case 'b':
                        out.append('\b');
                        break;
                    case 'f':
                        out.append('\f');
                        break;
                    case 'n':
                        out.append('\n');
                        break;
                    case 'r':
                        out.append('\r');
                        break;
                    case 't':
                        out.append('\t');
                        break;
                    case 'u':
                        if (position + 4 > text.length()) {
                            throw error("Truncated \\u escape");
                        }
                        out.append((char) Integer.parseInt(text.substring(position, position + 4), 16));
                        position += 4;
                        break;
                    default:
                        throw error("Invalid escape '\\" + e + "'");
                }
            }
        }

        private Double readNumber() {
            int start = position;
            while (position < text.length() && "+-0123456789.eE".indexOf(text.charAt(position)) >= 0) {
                position++;
            }
            try {
                return Double.parseDouble(text.substring(start, position));
            } catch (NumberFormatException ex) {
                throw error("Invalid number");
            }
        }

        private void expect(String word) {
            if (!text.startsWith(word, position)) {
                throw error("Expected '" + word + "'");
            }
            position += word.length();
        }

        private char peek() {
            if (position >= text.length()) {
                throw error("Unexpected end of the document");
            }
            return text.charAt(position);
        }

        void skipWhitespace() {
            while (position < text.length()) {
                char c = text.charAt(position);
                if (c != ' ' && c != '\t' && c != '\n' && c != '\r') {
                    return;
                }
                position++;
            }
        }

        IllegalArgumentException error(String message) {
            return new IllegalArgumentException(message + " at offset " + position + ".");
        }
    }
}
