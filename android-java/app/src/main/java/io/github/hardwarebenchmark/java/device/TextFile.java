package io.github.hardwarebenchmark.java.device;

import java.io.BufferedReader;
import java.io.File;
import java.io.FileInputStream;
import java.io.IOException;
import java.io.InputStreamReader;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;

/** Defensive readers for small pseudo-files (/proc, /sys), with the parsing rules of the .NET TextFile helper. */
final class TextFile {
    private TextFile() {
    }

    /** Trimmed content, or null when the file is missing, unreadable (permissions, SELinux) or empty. */
    static String read(File file) {
        StringBuilder text = new StringBuilder();
        try (InputStreamReader reader = new InputStreamReader(new FileInputStream(file), StandardCharsets.UTF_8)) {
            char[] buffer = new char[4096];
            int count;
            while ((count = reader.read(buffer)) > 0) {
                text.append(buffer, 0, count);
                if (text.length() > 1 << 20) {
                    break; // pseudo-files are small; never read a device node or a huge file by mistake
                }
            }
        } catch (IOException | RuntimeException ex) {
            return null;
        }
        if (text.length() > 0 && text.charAt(0) == '\uFEFF') {
            text.deleteCharAt(0); // File.ReadAllText drops a byte order mark while decoding
        }
        String value = trim(text.toString());
        int end = value.length();
        while (end > 0 && value.charAt(end - 1) == '\0') {
            end--;
        }
        value = value.substring(0, end);
        return value.isEmpty() ? null : value;
    }

    static List<String> readLines(File file) {
        List<String> lines = new ArrayList<>();
        try (BufferedReader reader = new BufferedReader(new InputStreamReader(new FileInputStream(file), StandardCharsets.UTF_8))) {
            String line;
            while ((line = reader.readLine()) != null) {
                lines.add(line);
            }
        } catch (IOException | RuntimeException ex) {
            return new ArrayList<>();
        }
        return lines;
    }

    static Long readLong(File file) {
        return parseLong(read(file));
    }

    static Double readDouble(File file) {
        String text = read(file);
        if (text == null) {
            return null;
        }
        try {
            return Double.parseDouble(text);
        } catch (NumberFormatException ex) {
            return null;
        }
    }

    static Long parseLong(String text) {
        if (text == null) {
            return null;
        }
        try {
            return Long.parseLong(trim(text));
        } catch (NumberFormatException ex) {
            return null;
        }
    }

    static Integer parseInt(String text) {
        if (text == null) {
            return null;
        }
        try {
            return Integer.parseInt(trim(text));
        } catch (NumberFormatException ex) {
            return null;
        }
    }

    /** Hexadecimal ids such as "0x10de" or "10de" (at most 8 digits, read as a 32-bit value like int.TryParse). */
    static Integer parseHex(String text) {
        if (text == null) {
            return null;
        }
        String digits = trim(text).replace("0x", "").replace("0X", "");
        if (digits.isEmpty() || digits.length() > 8) {
            return null;
        }
        for (int i = 0; i < digits.length(); i++) {
            if (Character.digit(digits.charAt(i), 16) < 0) {
                return null;
            }
        }
        return (int) Long.parseLong(digits, 16);
    }

    /** KEY=value / KEY="value" files such as /etc/os-release. */
    static Map<String, String> readKeyValues(File file) {
        Map<String, String> result = new LinkedHashMap<>();
        for (String line : readLines(file)) {
            int index = line.indexOf('=');
            if (index <= 0 || line.startsWith("#")) {
                continue;
            }
            String value = trim(line.substring(index + 1));
            int start = 0;
            int end = value.length();
            while (start < end && (value.charAt(start) == '"' || value.charAt(start) == '\'')) {
                start++;
            }
            while (end > start && (value.charAt(end - 1) == '"' || value.charAt(end - 1) == '\'')) {
                end--;
            }
            result.put(trim(line.substring(0, index)), value.substring(start, end));
        }
        return result;
    }

    /** Kernel CPU lists such as "0-3,8,10-11". */
    static List<Integer> parseCpuList(String list) {
        List<Integer> cpus = new ArrayList<>();
        if (list == null || trim(list).isEmpty()) {
            return cpus;
        }
        for (String raw : list.split(",")) {
            String part = trim(raw);
            if (part.isEmpty()) {
                continue;
            }
            int dash = part.indexOf('-');
            Integer first = dash > 0 ? parseInt(part.substring(0, dash)) : null;
            Integer last = dash > 0 ? parseInt(part.substring(dash + 1)) : null;
            if (first != null && last != null) {
                for (int cpu = first; cpu <= last; cpu++) {
                    cpus.add(cpu);
                }
            } else {
                Integer single = parseInt(part);
                if (single != null) {
                    cpus.add(single);
                }
            }
        }
        return cpus;
    }

    /** Sizes such as "48K", "2048K", "32M" (sysfs cache sizes). */
    static Long parseSize(String text) {
        if (text == null || trim(text).isEmpty()) {
            return null;
        }
        text = trim(text);
        long multiplier;
        switch (Character.toUpperCase(text.charAt(text.length() - 1))) {
            case 'K':
                multiplier = 1024L;
                break;
            case 'M':
                multiplier = 1024L * 1024;
                break;
            case 'G':
                multiplier = 1024L * 1024 * 1024;
                break;
            default:
                multiplier = 1;
                break;
        }
        Long value = parseLong(multiplier == 1 ? text : text.substring(0, text.length() - 1));
        return value == null ? null : value * multiplier;
    }

    /** String.Trim of .NET: removes the characters for which char.IsWhiteSpace is true. */
    static String trim(String text) {
        int start = 0;
        int end = text.length();
        while (start < end && isWhiteSpace(text.charAt(start))) {
            start++;
        }
        while (end > start && isWhiteSpace(text.charAt(end - 1))) {
            end--;
        }
        return text.substring(start, end);
    }

    static boolean isWhiteSpace(char c) {
        return (c >= '\t' && c <= '\r') || c == '\u0085' || Character.isSpaceChar(c);
    }

    static boolean containsIgnoreCase(String text, String part) {
        return text.toLowerCase(Locale.ROOT).contains(part.toLowerCase(Locale.ROOT));
    }
}
