package io.github.hardwarebenchmark.java.desktop.cli;

import java.io.PrintStream;
import java.io.UnsupportedEncodingException;
import java.util.Collections;
import java.util.List;
import java.util.Set;

/**
 * Console helpers, as the .NET CLI's ConsoleUi: results go to stdout; progress, warnings and errors go to stderr so
 * that stdout can be piped. Live progress lines are only redrawn on interactive terminals.
 */
final class ConsoleUi {
    static final String UNAVAILABLE = "unavailable";

    private static final Object GATE = new Object();
    private static final boolean INTERACTIVE = System.console() != null && isBlank(System.getenv("CI"));
    private static final boolean COLOR = INTERACTIVE && isBlank(System.getenv("NO_COLOR"));
    private static PrintStream out = System.out;
    private static PrintStream err = System.err;
    private static int statusLength;

    private ConsoleUi() {
    }

    /** UTF-8 streams (the output is English with invariant numbers, but names and paths may be anything). */
    static void initialize() {
        try {
            out = new PrintStream(System.out, true, "UTF-8");
            err = new PrintStream(System.err, true, "UTF-8");
        } catch (UnsupportedEncodingException ignored) {
            // every JVM has UTF-8
        }
    }

    static PrintStream out() {
        return out;
    }

    static void heading(String text) {
        synchronized (GATE) {
            clearStatus();
            out.println();
            out.println(COLOR ? "\u001b[1m" + text + "\u001b[0m" : text);
        }
    }

    static void line(String text) {
        synchronized (GATE) {
            clearStatus();
            out.println(text);
        }
    }

    static void line() {
        line("");
    }

    static void keyValue(String key, String value) {
        StringBuilder padded = new StringBuilder(key).append(' ');
        while (padded.length() < 24) {
            padded.append('.');
        }
        line("  " + padded + " " + (value != null ? value : UNAVAILABLE));
    }

    static void warning(String text) {
        error(text, "warning");
    }

    static void error(String text) {
        error(text, "error");
    }

    private static void error(String text, String prefix) {
        synchronized (GATE) {
            clearStatus();
            String color = "error".equals(prefix) ? "\u001b[31m" : "\u001b[33m";
            err.println(COLOR ? color + prefix + ":\u001b[0m " + text : prefix + ": " + text);
        }
    }

    /** Progress note on stderr (always printed). */
    static void note(String text) {
        synchronized (GATE) {
            clearStatus();
            err.println(text);
        }
    }

    /** Transient status line (redrawn in place on terminals, not printed otherwise). */
    static void status(String text) {
        if (!INTERACTIVE) {
            return;
        }
        synchronized (GATE) {
            int width = 119;
            String shown = text.length() > width ? text.substring(0, width - 1) + "…" : text;
            StringBuilder line = new StringBuilder("\r").append(shown);
            for (int i = shown.length(); i < statusLength; i++) {
                line.append(' ');
            }
            err.print(line);
            err.flush();
            statusLength = shown.length();
        }
    }

    static void clearStatus() {
        synchronized (GATE) {
            if (statusLength > 0) {
                StringBuilder blank = new StringBuilder("\r");
                for (int i = 0; i < statusLength; i++) {
                    blank.append(' ');
                }
                err.print(blank.append('\r'));
                err.flush();
                statusLength = 0;
            }
        }
    }

    static void table(List<String> headers, List<List<String>> rows, Set<Integer> rightAligned) {
        Set<Integer> right = rightAligned != null ? rightAligned : Collections.<Integer>emptySet();
        int[] widths = new int[headers.size()];
        for (int i = 0; i < widths.length; i++) {
            widths[i] = headers.get(i).length();
        }
        for (List<String> row : rows) {
            for (int i = 0; i < widths.length && i < row.size(); i++) {
                widths[i] = Math.max(widths[i], row.get(i).length());
            }
        }
        line(format(headers, widths, right));
        StringBuilder rule = new StringBuilder(" ");
        for (int width : widths) {
            rule.append(' ');
            for (int i = 0; i < width; i++) {
                rule.append('-');
            }
            rule.append(' ');
        }
        line(rule.toString().replaceAll("\\s+$", ""));
        for (List<String> row : rows) {
            line(format(row, widths, right));
        }
    }

    private static String format(List<String> cells, int[] widths, Set<Integer> right) {
        StringBuilder line = new StringBuilder(" ");
        for (int i = 0; i < widths.length; i++) {
            String cell = i < cells.size() && cells.get(i) != null ? cells.get(i) : "";
            line.append(' ');
            if (right.contains(i)) {
                pad(line, widths[i] - cell.length());
                line.append(cell);
            } else {
                line.append(cell);
                pad(line, widths[i] - cell.length());
            }
            line.append(' ');
        }
        return line.toString().replaceAll("\\s+$", "");
    }

    private static void pad(StringBuilder text, int count) {
        for (int i = 0; i < count; i++) {
            text.append(' ');
        }
    }

    private static boolean isBlank(String value) {
        return value == null || value.trim().isEmpty();
    }
}
