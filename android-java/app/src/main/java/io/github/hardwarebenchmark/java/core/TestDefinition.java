package io.github.hardwarebenchmark.java.core;

/** Identity and nature of a test. Ids and versions are the .NET engine's, so results and scores line up. */
public final class TestDefinition {
    public final String id;
    public final int version;
    public final BenchmarkCategory category;
    public final String name;
    public final String unit;
    public final MetricDirection direction;
    public final WorkloadClass workloadClass;
    public final ThreadingMode threading;
    public final ScoreKind scoreKind;
    public final String description;
    public final String variant;

    public TestDefinition(String id, int version, BenchmarkCategory category, String name, String unit,
            MetricDirection direction, WorkloadClass workloadClass, ThreadingMode threading, ScoreKind scoreKind,
            String description, String variant) {
        this.id = id;
        this.version = version;
        this.category = category;
        this.name = name;
        this.unit = unit;
        this.direction = direction;
        this.workloadClass = workloadClass;
        this.threading = threading;
        this.scoreKind = scoreKind;
        this.description = description;
        this.variant = variant;
    }

    public TestDefinition(String id, BenchmarkCategory category, String name, String unit, MetricDirection direction,
            WorkloadClass workloadClass, ThreadingMode threading, ScoreKind scoreKind, String description) {
        this(id, 1, category, name, unit, direction, workloadClass, threading, scoreKind, description, null);
    }

    public String versionedId() {
        return id + "@" + version;
    }
}
