package io.github.hardwarebenchmark.java.ios;

import java.util.List;
import java.util.Locale;

/** The names and small rules of the iOS app that do not need iOS itself (tested on the build machine). */
final class IosNames {
    private IosNames() {
    }

    /** .NET's Architecture names. */
    static String architecture(boolean arm, boolean x86, boolean is64Bit) {
        if (arm) {
            return is64Bit ? "Arm64" : "Arm";
        }
        if (x86) {
            return is64Bit ? "X64" : "X86";
        }
        return "Unknown";
    }

    /** .NET runtime identifiers of iOS: ios-arm64, iossimulator-arm64, iossimulator-x64. */
    static String runtimeIdentifier(boolean simulator, String architecture) {
        return (simulator ? "iossimulator-" : "ios-") + architecture.toLowerCase(Locale.ROOT);
    }

    /** "iPhone (iPhone16,1)": UIKit's model with the model identifier, as the .NET app writes it. */
    static String deviceModel(String model, String identifier) {
        String name = blankToNull(model);
        String id = blankToNull(identifier);
        if (name != null && id != null) {
            return name + " (" + id + ")";
        }
        return name != null ? name : id;
    }

    /** "CPU family 0x8765edea" from hw.cpufamily (an unsigned 32-bit value). */
    static String cpuIdentification(Long family) {
        return family == null ? null : String.format(Locale.ROOT, "CPU family 0x%08x", family & 0xFFFFFFFFL);
    }

    /** UIKit's battery level (0...1, or -1 when unknown) in percent with one decimal, rounded as .NET's Math.Round. */
    static Double batteryPercent(float level) {
        return level >= 0f ? Math.rint(level * 100.0 * 10.0) / 10.0 : null;
    }

    /**
     * The language of the app's texts: the first of iOS's preferred localizations for this app ("pt-BR", "en"), which
     * follows the language chosen for the app in Settings.
     */
    static Locale locale(List<String> preferredLocalizations, Locale fallback) {
        if (preferredLocalizations != null) {
            for (String tag : preferredLocalizations) {
                if (tag != null && !tag.trim().isEmpty() && !tag.equalsIgnoreCase("Base")) {
                    return Locale.forLanguageTag(tag.trim().replace('_', '-'));
                }
            }
        }
        return fallback;
    }

    static String blankToNull(String value) {
        if (value == null) {
            return null;
        }
        String trimmed = value.trim();
        return trimmed.isEmpty() ? null : trimmed;
    }
}
