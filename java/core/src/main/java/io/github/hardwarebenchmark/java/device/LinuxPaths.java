package io.github.hardwarebenchmark.java.device;

import java.io.File;
import java.io.IOException;
import java.util.ArrayList;
import java.util.Collections;
import java.util.List;

/**
 * Resolves /proc and /sys paths against a root directory: "/" on the device, a fixture tree that mirrors the kernel
 * interfaces of a real phone in the unit tests.
 */
public final class LinuxPaths {
    public static final LinuxPaths LIVE = new LinuxPaths("/");

    private final String root;

    public LinuxPaths(String root) {
        this.root = root == null || root.isEmpty() ? "/" : root;
    }

    public boolean isLiveSystem() {
        return root.equals("/");
    }

    /** Maps an absolute kernel path ("/proc/cpuinfo") into the root. */
    public File get(String absolutePath) {
        if (isLiveSystem()) {
            return new File(absolutePath);
        }
        String relative = absolutePath;
        while (relative.startsWith("/")) {
            relative = relative.substring(1);
        }
        return new File(root, relative);
    }

    /** Final target of a (sysfs) symbolic link, or the path itself when it is not one; null when it does not exist. */
    public static String resolveMapped(File path) {
        try {
            if (!path.exists()) {
                return null;
            }
            return path.getCanonicalPath();
        } catch (IOException | SecurityException ex) {
            return null;
        }
    }

    public String resolveLink(String absolutePath) {
        return resolveMapped(get(absolutePath));
    }

    /** Name of the final component of a link target (for example the driver behind device/driver). */
    public String linkName(String absolutePath) {
        String target = resolveLink(absolutePath);
        return target == null ? null : fileName(target);
    }

    /** Entries of a directory whose name matches a pattern with '*' wildcards, sorted ordinally. */
    public List<File> directories(String absolutePath, String pattern) {
        return entries(get(absolutePath), pattern);
    }

    public List<File> directories(String absolutePath) {
        return directories(absolutePath, "*");
    }

    static List<File> entries(File directory, String pattern) {
        List<File> result = new ArrayList<>();
        String[] names;
        try {
            names = directory.list();
        } catch (SecurityException ex) {
            return result;
        }
        if (names == null) {
            return result;
        }
        List<String> sorted = new ArrayList<>();
        for (String name : names) {
            if (matches(name, pattern)) {
                sorted.add(name);
            }
        }
        Collections.sort(sorted);
        for (String name : sorted) {
            result.add(new File(directory, name));
        }
        return result;
    }

    /** Case-sensitive match of '*' wildcards (the only ones the readers use). */
    static boolean matches(String name, String pattern) {
        if (pattern.equals("*")) {
            return true;
        }
        String[] parts = pattern.split("\\*", -1);
        int position = 0;
        for (int i = 0; i < parts.length; i++) {
            String part = parts[i];
            if (i == 0) {
                if (!name.startsWith(part)) {
                    return false;
                }
                position = part.length();
            } else if (i == parts.length - 1) {
                return name.length() - part.length() >= position && name.endsWith(part);
            } else {
                int found = name.indexOf(part, position);
                if (found < 0) {
                    return false;
                }
                position = found + part.length();
            }
        }
        return position == name.length();
    }

    static String fileName(String path) {
        String trimmed = path;
        while (trimmed.length() > 1 && trimmed.endsWith("/")) {
            trimmed = trimmed.substring(0, trimmed.length() - 1);
        }
        int slash = trimmed.lastIndexOf('/');
        return slash >= 0 ? trimmed.substring(slash + 1) : trimmed;
    }
}
