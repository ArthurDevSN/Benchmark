package io.github.hardwarebenchmark.java.gpu;

import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

import io.github.hardwarebenchmark.java.core.DataSeries;
import io.github.hardwarebenchmark.java.core.SecondaryMetric;
import io.github.hardwarebenchmark.java.core.ValidationStatus;

/** What one GPU workload measured, before the common labelling turns it into a result. */
final class GpuMeasurement {
    /** Per-iteration values of the primary metric. */
    double[] values;
    ValidationStatus validation;
    String validationMessage;

    /** Workload parameters (part of the comparability key). */
    final Map<String, String> parameters = new LinkedHashMap<>();
    final Map<String, String> info = new LinkedHashMap<>();
    final List<SecondaryMetric> metrics = new ArrayList<>();
    final List<DataSeries> series = new ArrayList<>();
    final List<String> warnings = new ArrayList<>();
}
