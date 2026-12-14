package io.github.hardwarebenchmark.java.run;

import io.github.hardwarebenchmark.java.core.ScoreKind;
import io.github.hardwarebenchmark.java.report.Json;

import java.util.ArrayList;
import java.util.Collections;
import java.util.List;

/** Aggregated score of a {@link ScoreKind}. */
public final class CategoryScore {
    public final ScoreKind kind;
    public final double value;
    public final String modelVersion;
    /** True when some expected component was missing (unsupported, failed or invalid). */
    public final boolean isPartial;
    public final int componentsIncluded;
    public final int componentsExpected;
    /** Two scores are directly comparable only when their keys are equal. */
    public final String comparabilityKey;
    public final List<String> notes;

    public CategoryScore(ScoreKind kind, double value, String modelVersion, boolean isPartial, int componentsIncluded, int componentsExpected,
            String comparabilityKey, List<String> notes) {
        this.kind = kind;
        this.value = value;
        this.modelVersion = modelVersion;
        this.isPartial = isPartial;
        this.componentsIncluded = componentsIncluded;
        this.componentsExpected = componentsExpected;
        this.comparabilityKey = comparabilityKey;
        this.notes = Collections.unmodifiableList(new ArrayList<>(notes));
    }

    public Json.Obj toJson() {
        return new Json.Obj()
                .add("kind", kind)
                .add("value", value)
                .add("modelVersion", modelVersion)
                .add("isPartial", isPartial)
                .add("componentsIncluded", componentsIncluded)
                .add("componentsExpected", componentsExpected)
                .add("comparabilityKey", comparabilityKey)
                .add("notes", new ArrayList<Object>(notes));
    }
}
