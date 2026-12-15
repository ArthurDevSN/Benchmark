package io.github.hardwarebenchmark.java.report;

import io.github.hardwarebenchmark.java.core.BenchmarkCategory;
import io.github.hardwarebenchmark.java.core.DataSeries;
import io.github.hardwarebenchmark.java.core.SampleStatistics;
import io.github.hardwarebenchmark.java.core.SecondaryMetric;
import io.github.hardwarebenchmark.java.core.TestResult;
import io.github.hardwarebenchmark.java.run.BenchmarkRun;
import io.github.hardwarebenchmark.java.run.CategoryScore;

import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.security.NoSuchAlgorithmException;
import java.util.ArrayList;
import java.util.Collections;
import java.util.List;
import java.util.Map;

/**
 * Writes runs in the "hb-report" JSON format of the .NET app (format version 1) and computes their integrity hash
 * exactly as the .NET ReportSerializer does: SHA-256 of the canonical JSON (sorted keys, no whitespace) without the
 * hash itself, the import flags, the notes, the device name and the host name. A report exported here therefore
 * imports into the .NET app with a valid integrity check, next to the .NET runs of the same phone.
 */
public final class ReportSerializer {
    public static final String FORMAT_NAME = "hb-report";
    public static final int FORMAT_VERSION = 1;
    public static final String HASH_PREFIX = "sha256:";

    private static final String[][] EXCLUDED_FROM_HASH = {
        {"integrityHash"},
        {"isImported"},
        {"importSource"},
        {"notes"},
        {"device", "name"},
        {"hardware", "system", "hostName"},
    };

    /** Replacements applied to every string of a run (the app's private directory becomes "~"), like RunPrivacy. */
    private static volatile List<String[]> userPathReplacements = Collections.emptyList();
    /** Paths compare without case on Windows and macOS, as RunPrivacy compares them. */
    private static volatile boolean userPathsIgnoreCase;

    private ReportSerializer() {
    }

    /** Sets the directory that is written as "~" in every string of a run (the .NET app does the same with HOME). */
    public static void setUserDirectory(String directory) {
        List<String[]> list = new ArrayList<>();
        if (directory != null) {
            String trimmed = directory;
            while (trimmed.endsWith("/")) {
                trimmed = trimmed.substring(0, trimmed.length() - 1);
            }
            if (trimmed.length() > 3) {
                list.add(new String[] {trimmed, "~"});
            }
        }
        userPathsIgnoreCase = false;
        userPathReplacements = Collections.unmodifiableList(list);
    }

    /**
     * The desktop rules of the .NET RunPrivacy: the home directory is written as "~", and so is the user name in the
     * removable media paths (/media/user, /run/media/user, /Volumes/user). Paths compare without case when asked
     * (Windows and macOS file systems).
     */
    public static void setUserPaths(String homeDirectory, String userName, boolean ignoreCase) {
        List<String[]> list = new ArrayList<>();
        // As in .NET, the length is checked before the trailing separators are trimmed.
        if (homeDirectory != null && homeDirectory.length() > 3) {
            String trimmed = homeDirectory;
            while (trimmed.endsWith("/") || trimmed.endsWith("\\")) {
                trimmed = trimmed.substring(0, trimmed.length() - 1);
            }
            if (!trimmed.isEmpty()) {
                list.add(new String[] {trimmed, "~"});
            }
        }
        if (userName != null && userName.length() > 1) {
            list.add(new String[] {"/media/" + userName + "/", "/media/~/"});
            list.add(new String[] {"/run/media/" + userName + "/", "/run/media/~/"});
            list.add(new String[] {"/Volumes/" + userName, "/Volumes/~"});
        }
        userPathsIgnoreCase = ignoreCase;
        userPathReplacements = Collections.unmodifiableList(list);
    }

    /** The report document ("hb-report" envelope) with the given runs, indented. */
    public static String write(List<BenchmarkRun> runs, String generator, long exportedAtMillis) {
        List<Object> list = new ArrayList<>();
        for (BenchmarkRun run : runs) {
            list.add(toJson(run));
        }
        Json.Obj document = new Json.Obj()
                .add("format", FORMAT_NAME)
                .add("formatVersion", FORMAT_VERSION)
                .add("generator", generator)
                .add("exportedAt", Json.formatUtc(exportedAtMillis))
                .add("runs", list);
        return Json.write(document);
    }

    /** JSON tree of a run in the field order of the .NET BenchmarkRun, user paths removed. */
    public static Json.Obj toJson(BenchmarkRun run) {
        List<Object> categories = new ArrayList<>();
        for (BenchmarkCategory category : run.categories) {
            categories.add(category);
        }
        List<Object> tests = new ArrayList<>();
        for (TestResult test : run.tests) {
            tests.add(testToJson(test));
        }
        List<Object> scores = new ArrayList<>();
        for (CategoryScore score : run.scores) {
            scores.add(score.toJson());
        }
        Json.Obj obj = new Json.Obj()
                .add("id", run.id)
                .add("kind", "Benchmark")
                .add("startedAt", Json.formatUtc(run.startedAtMillis))
                .add("finishedAt", Json.formatUtc(run.finishedAtMillis))
                .add("mode", run.mode)
                .add("categories", categories)
                .add("suiteVersion", run.suiteVersion)
                .add("scoringModelVersion", run.scoringModelVersion)
                .add("appVersion", run.appVersion)
                .add("status", run.status)
                .add("statusMessage", run.statusMessage)
                .add("device", run.device.toJson())
                .add("hardware", run.hardware.toJson())
                .add("conditions", run.conditions.toJson())
                .add("tests", tests)
                .add("scores", scores)
                .add("integrityHash", run.integrityHash)
                .add("isImported", false)
                .add("notes", run.notes)
                .add("duration", Json.formatTimeSpan(run.durationTicks()));
        replaceUserPaths(obj, userPathReplacements);
        return obj;
    }

    /** JSON of a test result, with the read-only members the .NET serializer writes too (value, versionedId, isScorable). */
    public static Json.Obj testToJson(TestResult result) {
        List<Object> samples = new ArrayList<>();
        for (double sample : result.samples) {
            samples.add(sample);
        }
        Json.Obj parameters = new Json.Obj();
        for (Map.Entry<String, String> entry : result.parameters.entrySet()) {
            parameters.add(entry.getKey(), entry.getValue());
        }
        Json.Obj info = new Json.Obj();
        for (Map.Entry<String, String> entry : result.info.entrySet()) {
            info.add(entry.getKey(), entry.getValue());
        }
        List<Object> metrics = new ArrayList<>();
        for (SecondaryMetric metric : result.secondaryMetrics) {
            metrics.add(new Json.Obj()
                    .add("key", metric.key)
                    .add("name", metric.name)
                    .add("value", metric.value)
                    .add("unit", metric.unit)
                    .add("direction", metric.direction));
        }
        List<Object> series = new ArrayList<>();
        for (DataSeries curve : result.series) {
            List<Object> points = new ArrayList<>();
            for (double[] point : curve.points) {
                points.add(new Json.Obj().add("x", point[0]).add("y", point[1]));
            }
            series.add(new Json.Obj()
                    .add("key", curve.key)
                    .add("name", curve.name)
                    .add("xUnit", curve.xUnit)
                    .add("yUnit", curve.yUnit)
                    .add("points", points));
        }
        SampleStatistics statistics = result.statistics;
        return new Json.Obj()
                .add("testId", result.definition.id)
                .add("testVersion", result.definition.version)
                .add("category", result.definition.category)
                .add("name", result.definition.name)
                .add("unit", result.definition.unit)
                .add("direction", result.definition.direction)
                .add("class", result.definition.workloadClass)
                .add("threading", result.definition.threading)
                .add("scoreKind", result.scoreKind())
                .add("variant", result.definition.variant)
                .add("outcome", result.outcome)
                .add("outcomeMessage", result.outcomeMessage)
                .add("threads", result.threads)
                .add("samples", samples)
                .add("statistics", new Json.Obj()
                        .add("count", statistics.count)
                        .add("mean", statistics.mean)
                        .add("median", statistics.median)
                        .add("standardDeviation", statistics.standardDeviation)
                        .add("min", statistics.min)
                        .add("max", statistics.max)
                        .add("coefficientOfVariation", statistics.coefficientOfVariation)
                        .add("confidenceLow95", statistics.confidenceLow95)
                        .add("confidenceHigh95", statistics.confidenceHigh95)
                        .add("outlierCount", statistics.outlierCount))
                .add("validation", result.validation)
                .add("validationMessage", result.validationMessage)
                .add("score", result.score)
                .add("parameters", parameters)
                .add("info", info)
                .add("secondaryMetrics", metrics)
                .add("series", series)
                .add("warnings", new ArrayList<Object>(result.warnings))
                .add("duration", Json.formatTimeSpan(Math.round(result.durationSeconds * 1e7)))
                .add("value", result.value())
                .add("versionedId", result.definition.versionedId())
                .add("isScorable", result.isScorable());
    }

    public static String computeIntegrityHash(BenchmarkRun run) {
        return hashOf(toJson(run));
    }

    /** Integrity hash of a run's JSON tree (the excluded members are ignored, the tree is not modified). */
    public static String hashOf(Json.Obj runJson) {
        Json.Obj copy = (Json.Obj) deepCopy(runJson);
        for (String[] path : EXCLUDED_FROM_HASH) {
            Json.Obj parent = copy;
            for (int i = 0; i < path.length - 1 && parent != null; i++) {
                parent = parent.getObj(path[i]);
            }
            if (parent != null) {
                parent.remove(path[path.length - 1]);
            }
        }
        return HASH_PREFIX + hex(sha256(Json.canonical(copy).getBytes(StandardCharsets.UTF_8)));
    }

    /** Copy of a JSON tree that keeps every value's type (integers stay integers). */
    static Object deepCopy(Object node) {
        if (node instanceof Json.Obj) {
            Json.Obj copy = new Json.Obj();
            for (Map.Entry<String, Object> entry : ((Json.Obj) node).entries().entrySet()) {
                copy.add(entry.getKey(), deepCopy(entry.getValue()));
            }
            return copy;
        }
        if (node instanceof List) {
            List<Object> copy = new ArrayList<>();
            for (Object item : (List<?>) node) {
                copy.add(deepCopy(item));
            }
            return copy;
        }
        return node;
    }

    private static void replaceUserPaths(Object node, List<String[]> replacements) {
        if (replacements.isEmpty()) {
            return;
        }
        if (node instanceof Json.Obj) {
            Json.Obj obj = (Json.Obj) node;
            for (String key : new ArrayList<>(obj.entries().keySet())) {
                Object value = obj.get(key);
                if (value instanceof String) {
                    obj.replace(key, replace((String) value, replacements));
                } else {
                    replaceUserPaths(value, replacements);
                }
            }
        } else if (node instanceof List) {
            @SuppressWarnings("unchecked")
            List<Object> list = (List<Object>) node;
            for (int i = 0; i < list.size(); i++) {
                Object value = list.get(i);
                if (value instanceof String) {
                    list.set(i, replace((String) value, replacements));
                } else {
                    replaceUserPaths(value, replacements);
                }
            }
        }
    }

    /** The text with the user paths replaced, as every string of a stored run (tests). */
    static String redactUserPaths(String text) {
        return replace(text, userPathReplacements);
    }

    private static String replace(String text, List<String[]> replacements) {
        boolean ignoreCase = userPathsIgnoreCase;
        String result = text;
        for (String[] pair : replacements) {
            if (!ignoreCase) {
                if (result.contains(pair[0])) {
                    result = result.replace(pair[0], pair[1]);
                }
                continue;
            }
            int index = indexOfIgnoreCase(result, pair[0], 0);
            if (index < 0) {
                continue;
            }
            StringBuilder rewritten = new StringBuilder(result.length());
            int start = 0;
            while (index >= 0) {
                rewritten.append(result, start, index).append(pair[1]);
                start = index + pair[0].length();
                index = indexOfIgnoreCase(result, pair[0], start);
            }
            result = rewritten.append(result, start, result.length()).toString();
        }
        return result;
    }

    private static int indexOfIgnoreCase(String text, String part, int from) {
        for (int i = from; i + part.length() <= text.length(); i++) {
            if (text.regionMatches(true, i, part, 0, part.length())) {
                return i;
            }
        }
        return -1;
    }

    static byte[] sha256(byte[] data) {
        try {
            return MessageDigest.getInstance("SHA-256").digest(data);
        } catch (NoSuchAlgorithmException ex) {
            throw new IllegalStateException("SHA-256 is not available.", ex);
        }
    }

    static String hex(byte[] bytes) {
        StringBuilder text = new StringBuilder(bytes.length * 2);
        for (byte b : bytes) {
            text.append(Character.forDigit((b >> 4) & 0xF, 16)).append(Character.forDigit(b & 0xF, 16));
        }
        return text.toString();
    }
}
