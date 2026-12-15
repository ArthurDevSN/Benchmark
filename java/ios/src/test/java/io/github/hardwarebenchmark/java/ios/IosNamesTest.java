package io.github.hardwarebenchmark.java.ios;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertNull;

import org.junit.Test;

import java.util.Arrays;
import java.util.Collections;
import java.util.Locale;

public class IosNamesTest {
    @Test
    public void architecturesUseTheDotNetNames() {
        assertEquals("Arm64", IosNames.architecture(true, false, true));
        assertEquals("Arm", IosNames.architecture(true, false, false));
        assertEquals("X64", IosNames.architecture(false, true, true));
        assertEquals("Unknown", IosNames.architecture(false, false, true));
    }

    @Test
    public void runtimeIdentifiersFollowDotNet() {
        assertEquals("ios-arm64", IosNames.runtimeIdentifier(false, "Arm64"));
        assertEquals("iossimulator-arm64", IosNames.runtimeIdentifier(true, "Arm64"));
        assertEquals("iossimulator-x64", IosNames.runtimeIdentifier(true, "X64"));
    }

    @Test
    public void deviceModelJoinsModelAndIdentifier() {
        assertEquals("iPhone (iPhone16,1)", IosNames.deviceModel("iPhone", "iPhone16,1"));
        assertEquals("iPad14,1", IosNames.deviceModel(null, "iPad14,1"));
        assertEquals("iPad", IosNames.deviceModel("iPad", " "));
        assertNull(IosNames.deviceModel(" ", null));
    }

    @Test
    public void cpuFamilyIsUnsignedHex() {
        assertEquals("CPU family 0xda33d83d", IosNames.cpuIdentification((long) (int) 0xDA33D83DL));
        assertEquals("CPU family 0x0000002a", IosNames.cpuIdentification(42L));
        assertNull(IosNames.cpuIdentification(null));
    }

    @Test
    public void batteryLevelInPercentWithOneDecimal() {
        assertNull(IosNames.batteryPercent(-1f));
        assertEquals(Double.valueOf(85.0), IosNames.batteryPercent(0.85f));
        assertEquals(Double.valueOf(100.0), IosNames.batteryPercent(1f));
        assertEquals(Double.valueOf(12.3), IosNames.batteryPercent(0.123f));
        assertEquals(Double.valueOf(0.0), IosNames.batteryPercent(0f));
    }

    @Test
    public void localeIsTheFirstPreferredLocalization() {
        assertEquals(Locale.forLanguageTag("pt-BR"), IosNames.locale(Arrays.asList("pt-BR", "en"), Locale.ENGLISH));
        assertEquals(Locale.forLanguageTag("pt-BR"), IosNames.locale(Collections.singletonList("pt_BR"), Locale.ENGLISH));
        assertEquals(Locale.ENGLISH, IosNames.locale(Arrays.asList("Base", "en"), Locale.GERMAN));
        assertEquals(Locale.GERMAN, IosNames.locale(null, Locale.GERMAN));
        assertEquals(Locale.GERMAN, IosNames.locale(Collections.<String>emptyList(), Locale.GERMAN));
    }
}
