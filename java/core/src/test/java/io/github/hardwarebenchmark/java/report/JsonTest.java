package io.github.hardwarebenchmark.java.report;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertTrue;

import org.junit.Test;

import java.util.Arrays;
import java.util.List;

/**
 * The JSON writer must produce the bytes System.Text.Json produces, or the .NET app would reject the integrity hash
 * of an imported report. Expected strings were printed by .NET 10 (JsonSerializer with the report options).
 */
public final class JsonTest {
    @Test
    public void doubles_UseTheShortestRoundTripFormOfDotNet() {
        Object[][] cases = {
            {0.0, "0"}, {-0.0, "-0"}, {1.0, "1"}, {1.5, "1.5"}, {100.0, "100"}, {1e14, "100000000000000"},
            {1e15, "1000000000000000"}, {1e16, "10000000000000000"}, {1e17, "1E+17"}, {1e18, "1E+18"},
            {1.5e16, "15000000000000000"}, {1.5e17, "1.5E+17"}, {12345678901234567.0, "12345678901234568"},
            {123456789012345678.0, "1.2345678901234568E+17"}, {1234567890123456780.0, "1.2345678901234568E+18"},
            {99999999999999990.0, "99999999999999980"}, {1e16 + 2, "10000000000000002"}, {1e20, "1E+20"}, {1e21, "1E+21"},
            {0.001, "0.001"}, {0.0001, "0.0001"}, {0.00012, "0.00012"}, {9.99e-5, "9.99E-05"}, {1e-5, "1E-05"}, {-1e-5, "-1E-05"},
            {1.5e-5, "1.5E-05"}, {0.1, "0.1"}, {0.3, "0.3"}, {1.0 / 3, "0.3333333333333333"}, {2.0 / 3, "0.6666666666666666"},
            {1234.5678, "1234.5678"}, {-123.456, "-123.456"}, {5e-324, "5E-324"}, {Double.MAX_VALUE, "1.7976931348623157E+308"},
            {9007199254740993.0, "9007199254740992"}, {4.35, "4.35"}, {0.000123456, "0.000123456"}, {12345678.9, "12345678.9"},
            {1e-7, "1E-07"}, {123e-9, "1.23E-07"}, {1e300, "1E+300"}, {2.5e-310, "2.5E-310"}, {3e15, "3000000000000000"},
            {1.25e15, "1250000000000000"}, {0.7071067811865476, "0.7071067811865476"}, {-4.353, "-4.353"},
        };
        for (Object[] pair : cases) {
            assertEquals("value " + pair[0], pair[1], Json.formatDouble((Double) pair[0]));
        }
    }

    @Test
    public void namedFloatingPointLiterals_AreStrings() {
        assertEquals("[\"NaN\",\"Infinity\",\"-Infinity\"]",
                Json.canonical(Arrays.<Object>asList(Double.NaN, Double.POSITIVE_INFINITY, Double.NEGATIVE_INFINITY)));
    }

    @Test
    public void dates_AndDurations_HaveTheDotNetLayout() {
        // 2026-12-14T10:20:30Z
        long base = 1_797_243_630_000L;
        assertEquals("2026-12-14T10:20:30+00:00", Json.formatUtc(base));
        assertEquals("2026-12-14T10:20:30.5+00:00", Json.formatUtc(base + 500));
        assertEquals("2026-12-14T10:20:30.123+00:00", Json.formatUtc(base + 123));
        assertEquals("2026-12-14T10:20:30.01+00:00", Json.formatUtc(base + 10));
        assertEquals("1970-01-01T00:00:00+00:00", Json.formatUtc(0));
        assertEquals("2000-02-29T23:59:59.999+00:00", Json.formatUtc(951_868_799_999L));

        assertEquals("00:00:12.3456789", Json.formatTimeSpan(123_456_789L));
        assertEquals("1.01:01:01.5000000", Json.formatTimeSpan(Json.ticksFromSeconds(90061.5)));
        assertEquals("00:00:03", Json.formatTimeSpan(30_000_000L));
        assertEquals("00:00:00", Json.formatTimeSpan(0));
        assertEquals("00:00:01.2500000", Json.formatTimeSpan(12_500_000L));
        assertEquals("00:01:40.5000000", Json.formatTimeSpan(Json.ticksFromSeconds(100.5)));
    }

    @Test
    public void strings_AreEscapedLikeUnsafeRelaxedJsonEscaping() {
        StringBuilder out = new StringBuilder();
        Json.writeString(out, "a\"b\\c\n\t\u0001é<>&'+ü€😀 \u007f");
        assertEquals("\"a\\\"b\\\\c\\n\\t\\u0001é<>&'+ü€\\uD83D\\uDE00\\u2028\\u007F\"", out.toString());

        out.setLength(0);
        Json.writeString(out, "× ≥ µ — ° ± … ’ ã ç \u0080 \u009f   ­ \uFEFF � ͸   \r \b \f \u001f → μ ≤");
        assertEquals("\"× ≥ µ — ° ± … ’ ã ç \\u0080 \\u009F \\u00A0 ­ \\uFEFF � \\u0378 \\u2029 \\r \\b \\f \\u001F → μ ≤\"", out.toString());
    }

    @Test
    public void indentedAndCanonicalForms_MatchSystemTextJson() {
        Json.Obj obj = new Json.Obj()
                .add("zeta", 1)
                .add("alpha", Arrays.<Object>asList("x"))
                .add("empty", Arrays.asList())
                .add("nothing", null)
                .add("nested", new Json.Obj())
                .add("flag", true)
                .add("count", 3L);
        assertEquals("{\n  \"zeta\": 1,\n  \"alpha\": [\n    \"x\"\n  ],\n  \"empty\": [],\n  \"nested\": {},\n  \"flag\": true,\n  \"count\": 3\n}",
                Json.write(obj));
        assertEquals("{\"alpha\":[\"x\"],\"count\":3,\"empty\":[],\"flag\":true,\"nested\":{},\"zeta\":1}", Json.canonical(obj));
    }

    @Test
    public void parser_ReadsWhatTheWriterWrites() {
        Json.Obj obj = new Json.Obj()
                .add("text", "line\nquote\" é 😀")
                .add("number", 1.2345678901234568E+17)
                .add("list", Arrays.<Object>asList(1.5, false, new Json.Obj().add("k", "v")));
        Json.Obj parsed = (Json.Obj) Json.parse(Json.write(obj));
        assertEquals(Json.canonical(obj), Json.canonical(parsed));
        List<Object> list = parsed.getList("list");
        assertEquals(3, list.size());
        assertTrue(list.get(2) instanceof Json.Obj);
    }
}
