package io.github.hardwarebenchmark.java.scoring;

import io.github.hardwarebenchmark.java.report.Json;

import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.nio.charset.StandardCharsets;
import java.util.Collections;
import java.util.LinkedHashMap;
import java.util.Map;

/**
 * Reference throughput of every scored test on the documented reference system (a test score of 1000 means the same
 * result as that machine). The values are read from the very file the .NET app embeds (hbs-1.references.json, copied
 * into the APK's assets at build time), so both apps score against identical constants.
 */
public final class ScoringReferenceSet {
    public final String modelVersion;
    public final String suiteVersion;
    /** Keyed by versioned test id ("cpu.st.aes@1"), in the order of the file. */
    public final Map<String, ReferenceValue> tests;

    public static final class ReferenceValue {
        public final double value;
        public final String unit;

        public ReferenceValue(double value, String unit) {
            this.value = value;
            this.unit = unit;
        }
    }

    public ScoringReferenceSet(String modelVersion, String suiteVersion, Map<String, ReferenceValue> tests) {
        this.modelVersion = modelVersion;
        this.suiteVersion = suiteVersion;
        this.tests = Collections.unmodifiableMap(new LinkedHashMap<>(tests));
    }

    public boolean isCalibrated() {
        return !tests.isEmpty();
    }

    public static ScoringReferenceSet load(InputStream stream) throws IOException {
        ByteArrayOutputStream buffer = new ByteArrayOutputStream();
        byte[] chunk = new byte[16384];
        int count;
        while ((count = stream.read(chunk)) > 0) {
            buffer.write(chunk, 0, count);
        }
        return parse(new String(buffer.toByteArray(), StandardCharsets.UTF_8));
    }

    public static ScoringReferenceSet parse(String json) {
        Object root = Json.parse(json);
        if (!(root instanceof Json.Obj)) {
            throw new IllegalArgumentException("Invalid scoring reference document.");
        }
        Json.Obj document = (Json.Obj) root;
        String model = document.getString("modelVersion");
        String suite = document.getString("suiteVersion");
        Json.Obj tests = document.getObj("tests");
        if (model == null || suite == null || tests == null) {
            throw new IllegalArgumentException("Invalid scoring reference document: modelVersion, suiteVersion and tests are required.");
        }
        Map<String, ReferenceValue> values = new LinkedHashMap<>();
        for (Map.Entry<String, Object> entry : tests.entries().entrySet()) {
            if (!(entry.getValue() instanceof Json.Obj)) {
                throw new IllegalArgumentException("Invalid reference for " + entry.getKey() + ".");
            }
            Json.Obj reference = (Json.Obj) entry.getValue();
            Double value = reference.getDouble("value");
            String unit = reference.getString("unit");
            if (value == null || unit == null) {
                throw new IllegalArgumentException("The reference of " + entry.getKey() + " needs a value and a unit.");
            }
            values.put(entry.getKey(), new ReferenceValue(value, unit));
        }
        return new ScoringReferenceSet(model, suite, values);
    }
}
