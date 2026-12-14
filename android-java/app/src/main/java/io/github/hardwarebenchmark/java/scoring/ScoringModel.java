package io.github.hardwarebenchmark.java.scoring;

import io.github.hardwarebenchmark.java.core.BenchmarkCategory;
import io.github.hardwarebenchmark.java.core.BenchmarkMode;
import io.github.hardwarebenchmark.java.core.MetricDirection;
import io.github.hardwarebenchmark.java.core.ScoreKind;
import io.github.hardwarebenchmark.java.core.TestResult;
import io.github.hardwarebenchmark.java.run.CategoryScore;

import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.security.NoSuchAlgorithmException;
import java.util.ArrayList;
import java.util.Collection;
import java.util.Collections;
import java.util.Comparator;
import java.util.EnumMap;
import java.util.HashSet;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.Objects;
import java.util.Set;

/**
 * HardwareBenchmark Score, model HBS-1, ported from the .NET ScoringModel. Deterministic and reproducible:
 * <ul>
 * <li>test score = 1000 × (measured / reference) for higher-is-better metrics, 1000 × (reference / measured) otherwise;</li>
 * <li>group score (CPU single-core, CPU multi-core, GPU, GPU compute, memory, storage) = geometric mean of its tests;</li>
 * <li>CPU score = geometric mean of the single-core and multi-core scores;</li>
 * <li>overall score = weighted geometric mean of the group scores.</li>
 * </ul>
 * Only portable tests with a passed (or deterministic) validation are scored.
 */
public final class ScoringModel {
    public static final String CURRENT_VERSION = "HBS-1";
    public static final double BASE_SCORE = 1000.0;

    /** Weights of the overall score. GPU compute is reported separately and not part of the overall score. */
    public static final Map<ScoreKind, Double> OVERALL_WEIGHTS;

    static {
        Map<ScoreKind, Double> weights = new LinkedHashMap<>();
        weights.put(ScoreKind.CpuSingleCore, 0.20);
        weights.put(ScoreKind.CpuMultiCore, 0.25);
        weights.put(ScoreKind.Gpu, 0.25);
        weights.put(ScoreKind.Memory, 0.15);
        weights.put(ScoreKind.Storage, 0.15);
        OVERALL_WEIGHTS = Collections.unmodifiableMap(weights);
    }

    private static final ScoreKind[] GROUPS = {
        ScoreKind.CpuSingleCore, ScoreKind.CpuMultiCore, ScoreKind.Gpu, ScoreKind.GpuCompute, ScoreKind.Memory, ScoreKind.Storage,
    };

    public final ScoringReferenceSet references;

    public ScoringModel(ScoringReferenceSet references) {
        this.references = Objects.requireNonNull(references);
    }

    public String version() {
        return references.modelVersion;
    }

    /** Score of a single test, or null when it is not scorable (informational, invalid, or no reference). */
    public Double scoreTest(TestResult result) {
        ScoringReferenceSet.ReferenceValue reference = references.tests.get(result.definition.versionedId());
        if (!result.isScorable() || reference == null || reference.value <= 0) {
            return null;
        }
        if (!reference.unit.equals(result.definition.unit)) {
            return null;
        }
        double ratio = result.definition.direction == MetricDirection.HigherIsBetter
                ? result.value() / reference.value
                : reference.value / result.value();
        return BASE_SCORE * ratio;
    }

    /** Assigns the score of every test and returns the aggregated scores. */
    public List<CategoryScore> computeScores(List<TestResult> tests, BenchmarkMode mode, Collection<BenchmarkCategory> requestedCategories) {
        for (TestResult test : tests) {
            test.score = scoreTest(test);
        }
        List<CategoryScore> scores = new ArrayList<>();
        for (ScoreKind kind : GROUPS) {
            if (!requestedCategories.contains(categoryOf(kind))) {
                continue;
            }
            CategoryScore group = computeGroup(kind, tests, mode);
            if (group != null) {
                scores.add(group);
            }
        }
        CategoryScore st = find(scores, ScoreKind.CpuSingleCore);
        CategoryScore mt = find(scores, ScoreKind.CpuMultiCore);
        if (st != null && mt != null) {
            List<String> keys = new ArrayList<>();
            keys.add(st.comparabilityKey);
            keys.add(mt.comparabilityKey);
            scores.add(new CategoryScore(ScoreKind.Cpu, Math.sqrt(st.value * mt.value), version(), st.isPartial || mt.isPartial, 2, 2,
                    buildKey(ScoreKind.Cpu, mode, keys), new ArrayList<>()));
        }
        CategoryScore overall = computeOverall(scores, mode, requestedCategories);
        if (overall != null) {
            scores.add(overall);
        }
        return scores;
    }

    public static BenchmarkCategory categoryOf(ScoreKind kind) {
        switch (kind) {
            case CpuSingleCore:
            case CpuMultiCore:
            case Cpu:
                return BenchmarkCategory.Cpu;
            case Gpu:
            case GpuCompute:
                return BenchmarkCategory.Gpu;
            case Memory:
                return BenchmarkCategory.Memory;
            case Storage:
                return BenchmarkCategory.Storage;
            default:
                throw new IllegalArgumentException("Composite scores have no single category.");
        }
    }

    /**
     * Key that identifies the exact work definition of a test result: id, version and workload parameters. Results
     * with different keys must not be compared directly.
     */
    public static String testComparabilityKey(TestResult result) {
        StringBuilder builder = new StringBuilder(result.definition.versionedId());
        List<String> keys = new ArrayList<>(result.parameters.keySet());
        Collections.sort(keys);
        for (String key : keys) {
            builder.append('|').append(key).append('=').append(result.parameters.get(key));
        }
        return builder.toString();
    }

    private CategoryScore computeGroup(ScoreKind kind, List<TestResult> tests, BenchmarkMode mode) {
        Set<String> expected = new HashSet<>();
        for (String key : references.tests.keySet()) {
            if (expectedKindOf(key) == kind) {
                expected.add(key);
            }
        }
        List<TestResult> included = new ArrayList<>();
        for (TestResult test : tests) {
            if (test.scoreKind() == kind && test.score != null && test.score > 0) {
                included.add(test);
            }
        }
        if (included.isEmpty()) {
            return null;
        }
        // Stable sort by versioned id, ordinal (List.sort is stable, like LINQ OrderBy).
        included.sort(Comparator.comparing(test -> test.definition.versionedId()));
        double logSum = 0;
        for (TestResult test : included) {
            logSum += Math.log(test.score);
        }
        Set<String> includedIds = new HashSet<>();
        List<String> components = new ArrayList<>();
        for (TestResult test : included) {
            includedIds.add(test.definition.versionedId());
            components.add(testComparabilityKey(test));
        }
        List<String> missing = new ArrayList<>();
        for (String id : expected) {
            if (!includedIds.contains(id)) {
                missing.add(id);
            }
        }
        Collections.sort(missing);
        List<String> notes = new ArrayList<>();
        if (!missing.isEmpty()) {
            notes.add("Missing: " + String.join(", ", missing));
        }
        return new CategoryScore(kind, Math.exp(logSum / included.size()), version(), !missing.isEmpty(), included.size(),
                Math.max(expected.size(), included.size()), buildKey(kind, mode, components), notes);
    }

    private CategoryScore computeOverall(List<CategoryScore> scores, BenchmarkMode mode, Collection<BenchmarkCategory> requestedCategories) {
        List<CategoryScore> available = new ArrayList<>();
        for (CategoryScore score : scores) {
            if (OVERALL_WEIGHTS.containsKey(score.kind)) {
                available.add(score);
            }
        }
        if (available.isEmpty()) {
            return null;
        }
        double weightSum = 0;
        for (CategoryScore score : available) {
            weightSum += OVERALL_WEIGHTS.get(score.kind);
        }
        double logSum = 0;
        for (CategoryScore score : available) {
            logSum += OVERALL_WEIGHTS.get(score.kind) * Math.log(score.value);
        }
        int expectedKinds = 0;
        for (ScoreKind kind : OVERALL_WEIGHTS.keySet()) {
            if (requestedCategories.contains(categoryOf(kind))) {
                expectedKinds++;
            }
        }
        Set<ScoreKind> availableKinds = new HashSet<>();
        boolean anyPartial = false;
        List<String> components = new ArrayList<>();
        for (CategoryScore score : available) {
            availableKinds.add(score.kind);
            anyPartial |= score.isPartial;
            components.add(score.comparabilityKey);
        }
        List<String> missingKinds = new ArrayList<>();
        for (ScoreKind kind : OVERALL_WEIGHTS.keySet()) {
            if (!availableKinds.contains(kind)) {
                missingKinds.add(kind.name());
            }
        }
        boolean categoryNotRequested = false;
        for (BenchmarkCategory category : BenchmarkCategory.values()) {
            categoryNotRequested |= !requestedCategories.contains(category);
        }
        List<String> notes = new ArrayList<>();
        if (!missingKinds.isEmpty()) {
            notes.add("Missing groups: " + String.join(", ", missingKinds));
        }
        return new CategoryScore(ScoreKind.Overall, Math.exp(logSum / weightSum), version(),
                !missingKinds.isEmpty() || anyPartial || categoryNotRequested, available.size(),
                Math.max(OVERALL_WEIGHTS.size(), expectedKinds), buildKey(ScoreKind.Overall, mode, components), notes);
    }

    /** Test ids encode their score group: cpu.st.*, cpu.mt.*, gpu.*, gpu.compute.*, mem.*, storage.*. */
    static ScoreKind expectedKindOf(String versionedId) {
        String id = versionedId.split("@", -1)[0];
        if (id.startsWith("cpu.st.")) {
            return ScoreKind.CpuSingleCore;
        }
        if (id.startsWith("cpu.mt.")) {
            return ScoreKind.CpuMultiCore;
        }
        if (id.startsWith("gpu.compute.")) {
            return ScoreKind.GpuCompute;
        }
        if (id.startsWith("gpu.")) {
            return ScoreKind.Gpu;
        }
        if (id.startsWith("mem.")) {
            return ScoreKind.Memory;
        }
        return id.startsWith("storage.") ? ScoreKind.Storage : null;
    }

    private String buildKey(ScoreKind kind, BenchmarkMode mode, List<String> components) {
        List<String> sorted = new ArrayList<>(components);
        Collections.sort(sorted);
        byte[] hash;
        try {
            hash = MessageDigest.getInstance("SHA-256").digest(String.join("\n", sorted).getBytes(StandardCharsets.UTF_8));
        } catch (NoSuchAlgorithmException ex) {
            throw new IllegalStateException("SHA-256 is not available.", ex);
        }
        StringBuilder hex = new StringBuilder(12);
        for (int i = 0; i < 6; i++) {
            hex.append(Character.forDigit((hash[i] >> 4) & 0xF, 16)).append(Character.forDigit(hash[i] & 0xF, 16));
        }
        return version() + "/" + kind.name() + "/" + mode.name() + "/" + hex;
    }

    private static CategoryScore find(List<CategoryScore> scores, ScoreKind kind) {
        for (CategoryScore score : scores) {
            if (score.kind == kind) {
                return score;
            }
        }
        return null;
    }

    /** Scores of a run by kind, for display. */
    public static Map<ScoreKind, CategoryScore> byKind(List<CategoryScore> scores) {
        Map<ScoreKind, CategoryScore> map = new EnumMap<>(ScoreKind.class);
        for (CategoryScore score : scores) {
            map.put(score.kind, score);
        }
        return map;
    }
}
