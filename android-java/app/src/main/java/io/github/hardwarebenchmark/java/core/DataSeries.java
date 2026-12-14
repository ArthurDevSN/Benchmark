package io.github.hardwarebenchmark.java.core;

import java.util.List;

/** A curve recorded by a test (frame times, latency against buffer size...). */
public final class DataSeries {
    public final String key;
    public final String name;
    public final String xUnit;
    public final String yUnit;
    public final List<double[]> points;

    public DataSeries(String key, String name, String xUnit, String yUnit, List<double[]> points) {
        this.key = key;
        this.name = name;
        this.xUnit = xUnit;
        this.yUnit = yUnit;
        this.points = points;
    }
}
