package io.github.hardwarebenchmark.java.desktop.cli;

import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collections;
import java.util.HashMap;
import java.util.HashSet;
import java.util.List;
import java.util.Map;
import java.util.Set;

/**
 * Command-line tokens of one command: flags, options with a value ("--name value" or "--name=value", some
 * repeatable) and positional arguments. Unknown options are errors, as in System.CommandLine.
 */
final class Arguments {
    private final Map<String, String> aliases = new HashMap<>();
    private final Set<String> flags = new HashSet<>();
    private final Set<String> valued = new HashSet<>();
    private final Map<String, List<String>> values = new HashMap<>();
    private final Set<String> present = new HashSet<>();
    private final List<String> positional = new ArrayList<>();

    /** Declares a flag; the first name is the canonical one. */
    Arguments flag(String... names) {
        flags.add(names[0]);
        alias(names);
        return this;
    }

    /** Declares an option that takes a value. */
    Arguments option(String... names) {
        valued.add(names[0]);
        alias(names);
        return this;
    }

    private void alias(String[] names) {
        for (String name : names) {
            aliases.put(name, names[0]);
        }
    }

    Arguments parse(List<String> tokens) throws UsageException {
        for (int i = 0; i < tokens.size(); i++) {
            String token = tokens.get(i);
            if (token.equals("--")) {
                positional.addAll(tokens.subList(i + 1, tokens.size()));
                break;
            }
            if (!token.startsWith("-") || token.equals("-")) {
                positional.add(token);
                continue;
            }
            String name = token;
            String inline = null;
            int equals = token.indexOf('=');
            if (token.startsWith("--") && equals > 2) {
                name = token.substring(0, equals);
                inline = token.substring(equals + 1);
            }
            String canonical = aliases.get(name);
            if (canonical == null) {
                throw new UsageException("Unrecognized option '" + name + "'.");
            }
            present.add(canonical);
            if (flags.contains(canonical)) {
                if (inline != null) {
                    throw new UsageException("The option '" + name + "' takes no value.");
                }
                continue;
            }
            String value = inline;
            if (value == null) {
                if (i + 1 >= tokens.size()) {
                    throw new UsageException("Required argument missing for option: '" + name + "'.");
                }
                value = tokens.get(++i);
            }
            List<String> list = values.get(canonical);
            if (list == null) {
                list = new ArrayList<>();
                values.put(canonical, list);
            }
            list.add(value);
        }
        return this;
    }

    boolean has(String name) {
        return present.contains(name);
    }

    /** The last value given for the option, or null. */
    String value(String name) {
        List<String> list = values.get(name);
        return list == null || list.isEmpty() ? null : list.get(list.size() - 1);
    }

    /** Every value, comma-separated values split, blanks dropped (repeatable options such as --filter). */
    List<String> values(String name) {
        List<String> list = values.get(name);
        if (list == null) {
            return Collections.emptyList();
        }
        List<String> split = new ArrayList<>();
        for (String value : list) {
            for (String part : value.split(",")) {
                if (!part.trim().isEmpty()) {
                    split.add(part.trim());
                }
            }
        }
        return split;
    }

    /** The value, which must be one of the allowed ones (any case); null when the option is absent. */
    String choice(String name, String... allowed) throws UsageException {
        String value = value(name);
        if (value == null) {
            return null;
        }
        for (String candidate : allowed) {
            if (candidate.equalsIgnoreCase(value)) {
                return candidate;
            }
        }
        throw new UsageException("Argument '" + value + "' not recognized for " + name + ". Must be one of: " + String.join(", ", allowed) + ".");
    }

    Integer integer(String name, int min, int max) throws UsageException {
        String value = value(name);
        if (value == null) {
            return null;
        }
        try {
            int number = Integer.parseInt(value.trim());
            if (number >= min && number <= max) {
                return number;
            }
        } catch (NumberFormatException ignored) {
            // reported below
        }
        throw new UsageException(name + " must be between " + min + " and " + max + ".");
    }

    List<String> positional() {
        return Collections.unmodifiableList(positional);
    }

    static List<String> list(String... tokens) {
        return new ArrayList<>(Arrays.asList(tokens));
    }
}
