package io.github.hardwarebenchmark.java.core;

public final class SecondaryMetric {
    public final String key;
    public final String name;
    public final double value;
    public final String unit;
    public final MetricDirection direction;

    public SecondaryMetric(String key, String name, double value, String unit, MetricDirection direction) {
        this.key = key;
        this.name = name;
        this.value = value;
        this.unit = unit;
        this.direction = direction;
    }

    public SecondaryMetric(String key, String name, double value, String unit) {
        this(key, name, value, unit, MetricDirection.HigherIsBetter);
    }
}
