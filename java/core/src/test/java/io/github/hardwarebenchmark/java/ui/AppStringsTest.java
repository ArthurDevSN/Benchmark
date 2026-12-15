package io.github.hardwarebenchmark.java.ui;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertNotEquals;
import static org.junit.Assert.assertTrue;

import java.util.Locale;
import java.util.Map;
import java.util.TreeSet;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

import org.junit.Test;

/** The window texts of the desktop and iOS apps. */
public final class AppStringsTest {
    private static final Pattern ARGUMENT = Pattern.compile("%(\\d+\\$)?[sd]");

    @Test
    public void bothLanguagesHaveTheSameKeysAndArguments() {
        Map<String, String> english = AppStrings.table(false);
        Map<String, String> portuguese = AppStrings.table(true);
        // Every text is translated but the app's name, which Portuguese takes from the English table.
        TreeSet<String> untranslated = new TreeSet<>(english.keySet());
        untranslated.removeAll(portuguese.keySet());
        assertEquals(new TreeSet<>(java.util.Collections.singleton("app_name")), untranslated);
        assertTrue(english.keySet().containsAll(portuguese.keySet()));
        for (Map.Entry<String, String> entry : english.entrySet()) {
            String translated = portuguese.get(entry.getKey());
            if (translated == null) {
                continue;
            }
            assertFalse(entry.getKey(), entry.getValue().trim().isEmpty());
            assertFalse(entry.getKey(), translated.trim().isEmpty());
            assertEquals(entry.getKey(), arguments(entry.getValue()), arguments(translated));
        }
    }

    @Test
    public void platformVariantsWin_AndPortugueseFollowsTheLocale() {
        AppStrings desktop = AppStrings.of(AppStrings.Platform.DESKTOP, Locale.ENGLISH);
        AppStrings ios = AppStrings.of(AppStrings.Platform.IOS, Locale.ENGLISH);
        assertFalse(desktop.isPortuguese());
        assertNotEquals(desktop.get("keep_foreground"), ios.get("keep_foreground"));
        assertTrue(ios.get("keep_foreground").contains("iOS"));
        assertEquals("Start", desktop.get("start"));
        assertEquals("unknown_key", desktop.get("unknown_key"));

        AppStrings portugal = AppStrings.of(AppStrings.Platform.IOS, Locale.forLanguageTag("pt-PT"));
        AppStrings brazil = AppStrings.of(AppStrings.Platform.IOS, Locale.forLanguageTag("pt-BR"));
        assertTrue(portugal.isPortuguese());
        assertEquals("Iniciar", brazil.get("start"));
        assertEquals(desktop.get("app_name"), brazil.get("app_name"));
        assertTrue(brazil.get("keep_foreground").contains("iOS"));
        assertEquals("Teste 2 de 12: Latência", brazil.format("progress_test", 2, 12, "Latência"));
    }

    private static TreeSet<String> arguments(String text) {
        TreeSet<String> found = new TreeSet<>();
        Matcher matcher = ARGUMENT.matcher(text);
        while (matcher.find()) {
            found.add(matcher.group());
        }
        return found;
    }
}
