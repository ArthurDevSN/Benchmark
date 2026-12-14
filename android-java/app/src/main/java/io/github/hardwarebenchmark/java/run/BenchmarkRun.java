package io.github.hardwarebenchmark.java.run;

import io.github.hardwarebenchmark.java.core.BenchmarkCategory;
import io.github.hardwarebenchmark.java.core.BenchmarkMode;
import io.github.hardwarebenchmark.java.core.ScoreKind;
import io.github.hardwarebenchmark.java.core.TestResult;
import io.github.hardwarebenchmark.java.device.DeviceIdentity;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot;

import java.util.ArrayList;
import java.util.List;
import java.util.UUID;

/** A complete benchmark execution on one device (the .NET BenchmarkRun, kind "Benchmark"). */
public final class BenchmarkRun {
    public String id = UUID.randomUUID().toString();
    public long startedAtMillis;
    public long finishedAtMillis;
    public BenchmarkMode mode = BenchmarkMode.Standard;
    /** Categories requested by the user (the suite plan). */
    public List<BenchmarkCategory> categories = new ArrayList<>();
    public String suiteVersion = "";
    public String scoringModelVersion = "";
    public String appVersion = "";
    public RunStatus status = RunStatus.Completed;
    public String statusMessage;
    public DeviceIdentity device = new DeviceIdentity("", "", "", "");
    public HardwareSnapshot hardware = new HardwareSnapshot();
    public ExecutionConditions conditions = new ExecutionConditions();
    public List<TestResult> tests = new ArrayList<>();
    public List<CategoryScore> scores = new ArrayList<>();
    /** "sha256:" + SHA-256 of the canonical JSON (excluding this field): detects accidental modification. */
    public String integrityHash;
    public String notes;

    /** Duration in 100 ns ticks (TimeSpan), zero when the end is not after the start. */
    public long durationTicks() {
        return finishedAtMillis > startedAtMillis ? (finishedAtMillis - startedAtMillis) * 10_000L : 0;
    }

    public CategoryScore score(ScoreKind kind) {
        for (CategoryScore score : scores) {
            if (score.kind == kind) {
                return score;
            }
        }
        return null;
    }
}
