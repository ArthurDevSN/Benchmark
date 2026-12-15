package io.github.hardwarebenchmark.java.ui;

import io.github.hardwarebenchmark.java.core.BenchmarkCategory;
import io.github.hardwarebenchmark.java.core.BenchmarkMode;
import io.github.hardwarebenchmark.java.core.ScoreKind;
import io.github.hardwarebenchmark.java.core.SharedResources;
import io.github.hardwarebenchmark.java.core.TestOutcome;
import io.github.hardwarebenchmark.java.core.ValidationStatus;
import io.github.hardwarebenchmark.java.gpu.GpuQualityPreset;
import io.github.hardwarebenchmark.java.report.Json;
import io.github.hardwarebenchmark.java.run.RunStatus;

import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.nio.charset.StandardCharsets;
import java.text.NumberFormat;
import java.util.ArrayList;
import java.util.Collections;
import java.util.HashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/**
 * Names of categories, scores, statuses and tests as the .NET app shows them: its localization files are copied
 * into the assets (localization/Strings.*.json) by the build, so both apps use the same words in both languages.
 */
public final class Texts {
    /**
     * Java tests whose workload is not the .NET one: the .NET translation would describe the other workload.
     * Their English names come from the Java test definitions.
     */
    static final Map<String, String> PORTUGUESE_OVERRIDES;

    static {
        Map<String, String> map = new HashMap<>();
        map.put("cpu.st.simd", "Matemática vetorial SIMD (autovetorizada) (single-core)");
        map.put("cpu.mt.simd", "Matemática vetorial SIMD (autovetorizada) (multi-core)");
        map.put("cpu.isa.aes.st", "AES-256-CTR (criptografia da plataforma) (single-core)");
        map.put("cpu.isa.aes.mt", "AES-256-CTR (criptografia da plataforma) (multi-core)");
        map.put("mem.alloc.managed", "Alocação e liberação (GC do Java)");
        PORTUGUESE_OVERRIDES = Collections.unmodifiableMap(map);
    }

    /** Messages only the Java app stores (the .NET "msg.*" templates translate the shared ones). */
    static final Map<String, String> PORTUGUESE_JAVA_MESSAGES;

    static {
        Map<String, String> map = new HashMap<>();
        map.put("This is a debuggable (Debug) build of the app: ART runs it with reduced optimizations, results are not representative.",
                "Este é um build de depuração (Debug) do app: o ART o executa com otimizações reduzidas, os resultados não são representativos.");
        map.put("The Java runtime runs this app with reduced optimizations: results are not representative.",
                "O runtime Java executa este app com otimizações reduzidas: os resultados não são representativos.");
        map.put("The JVM runs in interpreted mode (-Xint): results are not representative.",
                "A JVM está em modo interpretado (-Xint): os resultados não são representativos.");
        map.put("A debugging agent (JDWP) is loaded: the JVM runs with reduced optimizations, results are not representative.",
                "Um agente de depuração (JDWP) está carregado: a JVM roda com otimizações reduzidas, os resultados não são representativos.");
        map.put("Java code cannot call malloc/free directly; the .NET version measures it.",
                "Código Java não consegue chamar malloc/free diretamente; a versão .NET mede este teste.");
        map.put("Cache bypass is not available on this platform: the OS cache is in use.",
                "Este sistema não permite contornar o cache: o cache do SO está em uso.");
        map.put("Cache bypass (O_DIRECT) needs page-aligned buffers, available to Java from Android 8.1: the OS cache is in use.",
                "Contornar o cache (O_DIRECT) exige buffers alinhados à página, disponíveis para Java a partir do Android 8.1: o cache do SO está em uso.");
        map.put("This Java runtime has no direct I/O (module jdk.unsupported): the OS cache is in use.",
                "Este runtime Java não tem E/S direta (módulo jdk.unsupported): o cache do SO está em uso.");
        map.put("The GPU tests need a Metal backend on iOS, which is not implemented yet (OpenGL ES is deprecated there).",
                "Os testes de GPU precisam de um backend Metal no iOS, que ainda não foi implementado (o OpenGL ES está obsoleto lá).");
        PORTUGUESE_JAVA_MESSAGES = Collections.unmodifiableMap(map);
    }

    private static final Pattern PLACEHOLDER = Pattern.compile("\\{(\\d+)}");
    private static final Pattern NUMBER = Pattern.compile("^(-?\\d+)(?:\\.(\\d+))?( ?%)?$");

    private final Map<String, String> selected;
    private final Map<String, String> english;
    private final boolean portuguese;
    private final Locale locale;
    private List<MessagePattern> messagePatterns;

    Texts(Map<String, String> english, Map<String, String> selected, boolean portuguese, Locale locale) {
        this.english = english;
        this.selected = selected;
        this.portuguese = portuguese;
        this.locale = locale;
    }

    /** A "msg.*" template: its English text with each {n} as a group. */
    private static final class MessagePattern {
        final Pattern pattern;
        final String key;

        MessagePattern(Pattern pattern, String key) {
            this.pattern = pattern;
            this.key = key;
        }
    }

    /** Portuguese for every "pt" locale (the translation is Brazilian Portuguese), English otherwise. */
    public static Texts load(Locale locale) throws IOException {
        boolean portuguese = "pt".equals(locale.getLanguage());
        Map<String, String> english;
        try (InputStream stream = SharedResources.open("localization/Strings.en.json")) {
            english = parse(stream);
        }
        if (!portuguese) {
            return new Texts(english, english, false, locale);
        }
        try (InputStream stream = SharedResources.open("localization/Strings.pt-BR.json")) {
            return new Texts(english, parse(stream), true, locale);
        }
    }

    static Map<String, String> parse(InputStream stream) throws IOException {
        ByteArrayOutputStream buffer = new ByteArrayOutputStream();
        byte[] chunk = new byte[16384];
        int read;
        while ((read = stream.read(chunk)) > 0) {
            buffer.write(chunk, 0, read);
        }
        Object root = Json.parse(new String(buffer.toByteArray(), StandardCharsets.UTF_8));
        Map<String, String> strings = new HashMap<>();
        if (root instanceof Json.Obj) {
            for (Map.Entry<String, Object> entry : ((Json.Obj) root).entries().entrySet()) {
                if (entry.getValue() instanceof String) {
                    strings.put(entry.getKey(), (String) entry.getValue());
                }
            }
        }
        return strings;
    }

    public boolean isPortuguese() {
        return portuguese;
    }

    /** Localized test name; the Java definition name (English) when there is no translation. */
    public String testName(String id, String definitionName) {
        if (portuguese && id != null) {
            String name = PORTUGUESE_OVERRIDES.get(id);
            if (name == null) {
                name = selected.get("test." + id);
            }
            if (name != null) {
                return name;
            }
        }
        return definitionName != null ? definitionName : id;
    }

    public String score(ScoreKind kind) {
        return get("score." + kind.name(), kind.name());
    }

    public String category(BenchmarkCategory category) {
        return get("category." + category.name(), category.name());
    }

    public String mode(BenchmarkMode mode) {
        return get("mode." + mode.name(), mode.name());
    }

    public String status(RunStatus status) {
        return get("status." + status.name(), status.name());
    }

    public String outcome(TestOutcome outcome) {
        return get("outcome." + outcome.name(), outcome.name());
    }

    public String validation(ValidationStatus validation) {
        return get("validation." + validation.name(), validation.name());
    }

    public String preset(GpuQualityPreset preset) {
        return get("preset." + preset.name(), preset.name());
    }

    /** "partial: 3 of 4 tests" (the .NET "score.partial" text). */
    public String partial(int included, int expected) {
        return get("score.partial", "partial: {0} of {1} tests")
                .replace("{0}", Integer.toString(included))
                .replace("{1}", Integer.toString(expected));
    }

    /**
     * A message results store in English (warnings, test notes), in this language: the .NET Localizer.Message rule.
     * A message that matches a "msg.*" template is shown with its translation, numbers in this locale and known
     * values (presets, thermal states, categories) translated; any other message is shown as it is.
     */
    public String message(String text) {
        if (!portuguese || text == null) {
            return text;
        }
        String java = PORTUGUESE_JAVA_MESSAGES.get(text);
        if (java != null) {
            return java;
        }
        for (MessagePattern candidate : messagePatterns()) {
            Matcher match = candidate.pattern.matcher(text);
            String template = selected.get(candidate.key);
            if (match.matches() && template != null) {
                List<String> arguments = new ArrayList<>();
                for (int i = 1; i <= match.groupCount(); i++) {
                    arguments.add(argument(match.group(i)));
                }
                return format(template, arguments);
            }
        }
        return text;
    }

    private synchronized List<MessagePattern> messagePatterns() {
        if (messagePatterns == null) {
            List<String> keys = new ArrayList<>();
            for (String key : english.keySet()) {
                if (key.startsWith("msg.")) {
                    keys.add(key);
                }
            }
            Collections.sort(keys);
            // A longer template first, so that a message is not taken by a shorter one that also matches it (stable sort).
            Collections.sort(keys, (a, b) -> Integer.compare(english.get(b).length(), english.get(a).length()));
            List<MessagePattern> patterns = new ArrayList<>();
            for (String key : keys) {
                StringBuilder regex = new StringBuilder("^");
                Matcher placeholder = PLACEHOLDER.matcher(english.get(key));
                int last = 0;
                while (placeholder.find()) {
                    regex.append(Pattern.quote(english.get(key).substring(last, placeholder.start()))).append("(.+?)");
                    last = placeholder.end();
                }
                regex.append(Pattern.quote(english.get(key).substring(last))).append('$');
                patterns.add(new MessagePattern(Pattern.compile(regex.toString(), Pattern.DOTALL), key));
            }
            messagePatterns = patterns;
        }
        return messagePatterns;
    }

    /** Numbers are stored invariant ("5.2 %"): shown with this locale's separator and the same decimals. */
    private String argument(String value) {
        Matcher number = NUMBER.matcher(value);
        if (number.matches()) {
            int decimals = number.group(2) != null ? number.group(2).length() : 0;
            double parsed = Double.parseDouble(number.group(1) + (number.group(2) != null ? "." + number.group(2) : ""));
            NumberFormat format = NumberFormat.getNumberInstance(locale);
            format.setGroupingUsed(false);
            format.setMinimumFractionDigits(decimals);
            format.setMaximumFractionDigits(decimals);
            return format.format(parsed) + (number.group(3) != null ? number.group(3) : "");
        }
        String known = get("preset." + value, null);
        if (known == null) {
            known = get("thermal." + value, null);
        }
        if (known == null) {
            known = get("category." + value, null);
        }
        return known != null ? known : value;
    }

    /** string.Format with plain {n} items, in one pass (an argument is never formatted again). */
    private static String format(String template, List<String> arguments) {
        StringBuilder result = new StringBuilder();
        Matcher placeholder = PLACEHOLDER.matcher(template);
        int last = 0;
        while (placeholder.find()) {
            result.append(template, last, placeholder.start());
            int index = Integer.parseInt(placeholder.group(1));
            result.append(index < arguments.size() ? arguments.get(index) : placeholder.group());
            last = placeholder.end();
        }
        return result.append(template.substring(last)).toString();
    }

    public String get(String key, String fallback) {
        String value = selected.get(key);
        if (value == null) {
            value = english.get(key);
        }
        return value != null ? value : fallback;
    }
}
