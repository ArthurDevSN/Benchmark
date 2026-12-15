package io.github.hardwarebenchmark.java.ui;

import java.util.HashMap;
import java.util.Locale;
import java.util.Map;

/**
 * The screen texts of the desktop and iOS apps, in English and Brazilian Portuguese (the Android app keeps the same
 * texts in its string resources). Test names, categories, modes and engine messages come from {@link Texts}, which
 * reads the .NET app's translations.
 */
public final class AppStrings {
    /** The app the texts are for: the hints about background work differ. */
    public enum Platform { DESKTOP, IOS }

    private static final String[][] ENGLISH = {
        {"app_name", "HardwareBenchmark Java"},
        {"subtitle", "Java version of the HardwareBenchmark engine: same tests, same scores, reports in the format of the .NET app."},
        {"device_loading", "Reading the device…"},
        {"device_unavailable", "Device information unavailable."},
        {"section_mode", "Mode"},
        {"mode_hint_quick", "3 iterations per test: a first look, less precise."},
        {"mode_hint_standard", "5 iterations per test: the mode for comparing devices."},
        {"mode_hint_extended", "10 iterations per test, plus the deep-analysis tests: takes much longer."},
        {"section_categories", "Categories"},
        {"section_gpu", "GPU"},
        {"gpu_preset", "Quality"},
        {"gpu_resolution", "Resolution"},
        {"gpu_api", "Graphics API"},
        {"gpu_api_auto", "Automatic"},
        {"section_storage", "Storage"},
        {"storage_folder", "Test folder"},
        {"storage_default", "Application data folder"},
        {"storage_choose", "Choose…"},
        {"storage_reset", "Default"},
        {"storage_direct_io", "Bypass the operating system cache"},
        {"start", "Start"},
        {"cancel", "Cancel"},
        {"cancelling", "Cancelling…"},
        {"select_category", "Select at least one category."},
        {"preparing", "Preparing…"},
        {"finishing", "Computing the scores…"},
        {"progress_test", "Test %1$d of %2$d: %3$s"},
        {"progress_time", "Elapsed %1$s · about %2$s left"},
        {"progress_elapsed", "Elapsed %1$s"},
        {"keep_foreground.DESKTOP", "Close other programs during the run. Results are best with the computer idle, cool and plugged in."},
        {"keep_foreground.IOS", "Keep the app open: iOS suspends apps in the background. Results are best with the device at rest, cool and charging."},
        {"results", "Results"},
        {"run_failed", "The run failed: %1$s"},
        {"save_failed", "The report could not be saved: %1$s"},
        {"no_scores", "No score: no scorable test was completed."},
        {"scores_comparable", "Scores are comparable between devices for the same mode (and, for the GPU, the same quality and resolution)."},
        {"warnings", "Warnings"},
        {"tests", "Tests"},
        {"test_score", "score %1$s"},
        {"saved_as", "Saved as %1$s"},
        {"export", "Save as…"},
        {"share", "Share"},
        {"share_title", "Share report"},
        {"open_folder", "Open folder"},
        {"saved_reports", "Saved reports"},
        {"no_saved_reports", "No saved reports yet."},
        {"export_done", "Report saved."},
        {"no_app", "No app can handle this action."},
        {"language", "Language"},
        {"language_system", "System language"},
        {"close", "Close"},
    };

    private static final String[][] PORTUGUESE = {
        {"subtitle", "Versão em Java do motor do HardwareBenchmark: mesmos testes, mesmas pontuações, relatórios no formato do app .NET."},
        {"device_loading", "Lendo o aparelho…"},
        {"device_unavailable", "Informações do aparelho indisponíveis."},
        {"section_mode", "Modo"},
        {"mode_hint_quick", "3 iterações por teste: uma primeira visão, menos precisa."},
        {"mode_hint_standard", "5 iterações por teste: o modo para comparar aparelhos."},
        {"mode_hint_extended", "10 iterações por teste, mais os testes de análise aprofundada: demora bem mais."},
        {"section_categories", "Categorias"},
        {"section_gpu", "GPU"},
        {"gpu_preset", "Qualidade"},
        {"gpu_resolution", "Resolução"},
        {"gpu_api", "API gráfica"},
        {"gpu_api_auto", "Automática"},
        {"section_storage", "Armazenamento"},
        {"storage_folder", "Pasta do teste"},
        {"storage_default", "Pasta de dados do aplicativo"},
        {"storage_choose", "Escolher…"},
        {"storage_reset", "Padrão"},
        {"storage_direct_io", "Contornar o cache do sistema operacional"},
        {"start", "Iniciar"},
        {"cancel", "Cancelar"},
        {"cancelling", "Cancelando…"},
        {"select_category", "Selecione pelo menos uma categoria."},
        {"preparing", "Preparando…"},
        {"finishing", "Calculando as pontuações…"},
        {"progress_test", "Teste %1$d de %2$d: %3$s"},
        {"progress_time", "Decorrido %1$s · faltam cerca de %2$s"},
        {"progress_elapsed", "Decorrido %1$s"},
        {"keep_foreground.DESKTOP", "Feche outros programas durante a execução. Os resultados são melhores com o computador ocioso, frio e ligado na tomada."},
        {"keep_foreground.IOS", "Mantenha o app aberto: o iOS suspende apps em segundo plano. Os resultados são melhores com o aparelho em repouso, frio e carregando."},
        {"results", "Resultados"},
        {"run_failed", "A execução falhou: %1$s"},
        {"save_failed", "Não foi possível salvar o relatório: %1$s"},
        {"no_scores", "Sem pontuação: nenhum teste pontuável foi concluído."},
        {"scores_comparable", "As pontuações são comparáveis entre aparelhos no mesmo modo (e, na GPU, na mesma qualidade e resolução)."},
        {"warnings", "Avisos"},
        {"tests", "Testes"},
        {"test_score", "pontuação %1$s"},
        {"saved_as", "Salvo como %1$s"},
        {"export", "Salvar como…"},
        {"share", "Compartilhar"},
        {"share_title", "Compartilhar relatório"},
        {"open_folder", "Abrir pasta"},
        {"saved_reports", "Relatórios salvos"},
        {"no_saved_reports", "Ainda não há relatórios salvos."},
        {"export_done", "Relatório salvo."},
        {"no_app", "Nenhum app consegue executar esta ação."},
        {"language", "Idioma"},
        {"language_system", "Idioma do sistema"},
        {"close", "Fechar"},
    };

    private final Map<String, String> strings = new HashMap<>();
    private final Platform platform;
    private final Locale locale;
    private final boolean portuguese;

    private AppStrings(Platform platform, Locale locale) {
        this.platform = platform;
        this.locale = locale;
        this.portuguese = "pt".equals(locale.getLanguage());
        for (String[] entry : ENGLISH) {
            strings.put(entry[0], entry[1]);
        }
        if (portuguese) {
            for (String[] entry : PORTUGUESE) {
                strings.put(entry[0], entry[1]);
            }
        }
    }

    /** Portuguese for every "pt" locale (the translation is Brazilian Portuguese), English otherwise, as {@link Texts}. */
    public static AppStrings of(Platform platform, Locale locale) {
        return new AppStrings(platform, locale);
    }

    public boolean isPortuguese() {
        return portuguese;
    }

    public Locale locale() {
        return locale;
    }

    /** The text of a key (a platform variant "key.DESKTOP" wins); the key itself when it is unknown. */
    public String get(String key) {
        String value = strings.get(key + "." + platform.name());
        if (value == null) {
            value = strings.get(key);
        }
        return value != null ? value : key;
    }

    /** The text with its %1$s-style arguments filled in. */
    public String format(String key, Object... arguments) {
        return String.format(locale, get(key), arguments);
    }

    static Map<String, String> table(boolean portugueseTable) {
        Map<String, String> table = new HashMap<>();
        for (String[] entry : portugueseTable ? PORTUGUESE : ENGLISH) {
            table.put(entry[0], entry[1]);
        }
        return table;
    }
}
