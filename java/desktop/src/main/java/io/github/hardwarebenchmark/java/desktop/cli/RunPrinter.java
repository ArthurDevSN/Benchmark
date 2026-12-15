package io.github.hardwarebenchmark.java.desktop.cli;

import io.github.hardwarebenchmark.java.core.BenchmarkCategory;
import io.github.hardwarebenchmark.java.core.SecondaryMetric;
import io.github.hardwarebenchmark.java.core.TestOutcome;
import io.github.hardwarebenchmark.java.core.TestResult;
import io.github.hardwarebenchmark.java.core.ValidationStatus;
import io.github.hardwarebenchmark.java.core.WorkloadClass;
import io.github.hardwarebenchmark.java.report.Json;
import io.github.hardwarebenchmark.java.report.ReportSerializer;
import io.github.hardwarebenchmark.java.run.BenchmarkRun;
import io.github.hardwarebenchmark.java.run.CategoryScore;
import io.github.hardwarebenchmark.java.run.ExecutionConditions;

import java.time.Instant;
import java.time.ZoneId;
import java.time.format.DateTimeFormatter;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.HashSet;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;

/** Plain-text summaries of runs on stdout (English, invariant number format, stable for scripts), as the .NET CLI prints them. */
final class RunPrinter {
    private RunPrinter() {
    }

    static void print(BenchmarkRun run) {
        ConsoleUi.heading("Benchmark result");
        ConsoleUi.keyValue("Run id", run.id);
        ConsoleUi.keyValue("Device", run.device.name);
        ConsoleUi.keyValue("Started", DateTimeFormatter.ofPattern("yyyy-MM-dd HH:mm:ss xxx", Locale.ROOT)
                .format(Instant.ofEpochMilli(run.startedAtMillis).atZone(ZoneId.systemDefault())));
        ConsoleUi.keyValue("Duration", Formats.duration(run.durationTicks() / 1e7));
        ConsoleUi.keyValue("Mode", run.mode.name());
        List<String> categories = new ArrayList<>();
        for (BenchmarkCategory category : run.categories) {
            categories.add(category.name());
        }
        ConsoleUi.keyValue("Categories", String.join(", ", categories));
        ConsoleUi.keyValue("Status", run.status + (run.statusMessage != null ? " — " + run.statusMessage : ""));
        List<String> versions = new ArrayList<>();
        addVersion(versions, "app", run.appVersion);
        addVersion(versions, "suite", run.suiteVersion);
        addVersion(versions, "scoring", run.scoringModelVersion);
        ConsoleUi.keyValue("Versions", String.join(", ", versions));
        ConsoleUi.keyValue("Integrity", run.integrityHash != null
                ? run.integrityHash.substring(0, Math.min(run.integrityHash.length(), 23)) + "… (" + integrity(run) + ")"
                : "none");
        if (run.notes != null && !run.notes.trim().isEmpty()) {
            ConsoleUi.keyValue("Notes", run.notes);
        }
        printScores(run);
        printTests(run.tests);
        printConditions(run.conditions);
    }

    private static void addVersion(List<String> versions, String name, String value) {
        if (value != null && !value.isEmpty()) {
            versions.add(name + " " + value);
        }
    }

    /** "Valid" when the stored hash matches the run as it is serialized now, as .NET's VerifyIntegrity. */
    private static String integrity(BenchmarkRun run) {
        Json.Obj json = ReportSerializer.toJson(run);
        return run.integrityHash.equals(ReportSerializer.hashOf(json)) ? "Valid" : "Mismatch";
    }

    static void printScores(BenchmarkRun run) {
        ConsoleUi.heading("Scores");
        if (run.scores.isEmpty()) {
            ConsoleUi.line("  No scores: " + (run.statusMessage != null ? run.statusMessage : "no scorable test completed."));
            return;
        }
        List<List<String>> rows = new ArrayList<>();
        for (CategoryScore score : run.scores) {
            rows.add(Arrays.asList(score.kind.name(), Formats.number(score.value), score.componentsIncluded + "/" + score.componentsExpected,
                    score.isPartial ? "partial" : ""));
        }
        ConsoleUi.table(Arrays.asList("Score", "Value", "Components", "Notes"), rows, new HashSet<>(Arrays.asList(1)));
    }

    static void printTests(List<TestResult> tests) {
        Map<BenchmarkCategory, List<TestResult>> groups = new LinkedHashMap<>();
        boolean accelerated = false;
        for (TestResult test : tests) {
            List<TestResult> group = groups.get(test.definition.category);
            if (group == null) {
                group = new ArrayList<>();
                groups.put(test.definition.category, group);
            }
            group.add(test);
            accelerated |= test.definition.workloadClass == WorkloadClass.Accelerated;
        }
        for (Map.Entry<BenchmarkCategory, List<TestResult>> group : groups.entrySet()) {
            ConsoleUi.heading(group.getKey().name() + " tests");
            List<List<String>> rows = new ArrayList<>();
            for (TestResult test : group.getValue()) {
                rows.add(row(test));
            }
            ConsoleUi.table(Arrays.asList("Test", "Threads", "Result", "Unit", "CV", "Check", "Score", "Notes"), rows,
                    new HashSet<>(Arrays.asList(1, 2, 4, 6)));
            printSecondaryMetrics(group.getValue());
        }
        if (accelerated) {
            ConsoleUi.line();
            ConsoleUi.line("  * Accelerated path (instruction set or platform specific): reported separately and not used by the scores.");
        }
    }

    private static void printSecondaryMetrics(List<TestResult> tests) {
        List<List<String>> rows = new ArrayList<>();
        for (TestResult test : tests) {
            if (test.outcome != TestOutcome.Completed) {
                continue;
            }
            for (int i = 0; i < test.secondaryMetrics.size(); i++) {
                SecondaryMetric metric = test.secondaryMetrics.get(i);
                rows.add(Arrays.asList(i == 0 ? test.definition.name : "", metric.name, Formats.measurement(metric.value), metric.unit));
            }
        }
        if (rows.isEmpty()) {
            return;
        }
        ConsoleUi.line();
        ConsoleUi.line("  Additional metrics:");
        ConsoleUi.table(Arrays.asList("Test", "Metric", "Value", "Unit"), rows, new HashSet<>(Arrays.asList(2)));
    }

    static List<String> row(TestResult test) {
        String name = test.definition.name;
        String variant = test.definition.variant;
        if (variant != null && !name.toLowerCase(Locale.ROOT).contains(variant.toLowerCase(Locale.ROOT))) {
            name += " [" + variant + "]";
        }
        if (test.definition.workloadClass == WorkloadClass.Accelerated) {
            name += " *";
        }
        String threads = Integer.toString(test.threads);
        if (test.outcome != TestOutcome.Completed) {
            return Arrays.asList(name, threads, test.outcome.name(), "", "", "", "", test.outcomeMessage != null ? test.outcomeMessage : "");
        }
        List<String> notes = new ArrayList<>();
        if (test.statistics.outlierCount > 0) {
            notes.add(test.statistics.outlierCount + " outlier(s)");
        }
        notes.addAll(test.warnings);
        if (test.validation == ValidationStatus.Failed && test.validationMessage != null) {
            notes.add(0, test.validationMessage);
        }
        String check;
        switch (test.validation) {
            case Passed:
                check = "ok";
                break;
            case Unverified:
                check = "unverified";
                break;
            case Failed:
                check = "FAILED";
                break;
            default:
                check = "-";
                break;
        }
        return Arrays.asList(name, threads, Formats.measurement(test.value()), test.definition.unit,
                String.format(Locale.ROOT, "%.1f%%", test.statistics.coefficientOfVariation * 100), check,
                test.score != null ? Formats.number(test.score) : "-", String.join("; ", notes));
    }

    static void printConditions(ExecutionConditions conditions) {
        ConsoleUi.heading("Conditions");
        ConsoleUi.keyValue("Runtime", conditions.runtimeVersion + " (" + conditions.runtimeIdentifier + "), " + conditions.codeGeneration);
        ConsoleUi.keyValue("Optimized build", conditions.isOptimizedBuild ? "yes" : "NO (results are not representative)");
        ConsoleUi.keyValue("Power at start", conditions.powerAtStart.source
                + (conditions.powerAtStart.powerMode != null ? ", " + conditions.powerAtStart.powerMode : ""));
        ConsoleUi.keyValue("Background CPU load", conditions.backgroundCpuLoadPercent != null
                ? String.format(Locale.ROOT, "%.1f %%", conditions.backgroundCpuLoadPercent) : null);
        if (conditions.storageTarget != null) {
            String device = conditions.storageTarget.model != null ? conditions.storageTarget.model
                    : conditions.storageTarget.deviceName != null ? conditions.storageTarget.deviceName : ConsoleUi.UNAVAILABLE;
            ConsoleUi.keyValue("Storage target", device + " (" + conditions.storageTarget.mediaType + ")");
        }
        for (String warning : conditions.warnings) {
            ConsoleUi.line("  ! " + warning);
        }
    }
}
