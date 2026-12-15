package io.github.hardwarebenchmark.java.desktop.ui;

import com.formdev.flatlaf.FlatLightLaf;

import io.github.hardwarebenchmark.java.core.BenchmarkCategory;
import io.github.hardwarebenchmark.java.core.BenchmarkMode;
import io.github.hardwarebenchmark.java.core.ScoreKind;
import io.github.hardwarebenchmark.java.core.TestOutcome;
import io.github.hardwarebenchmark.java.core.TestResult;
import io.github.hardwarebenchmark.java.core.ValidationStatus;
import io.github.hardwarebenchmark.java.desktop.DesktopServices;
import io.github.hardwarebenchmark.java.desktop.cli.Cli;
import io.github.hardwarebenchmark.java.desktop.platform.DesktopPlatform;
import io.github.hardwarebenchmark.java.device.DeviceIdentity;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot;
import io.github.hardwarebenchmark.java.device.RuntimeDescription;
import io.github.hardwarebenchmark.java.gpu.GpuApi;
import io.github.hardwarebenchmark.java.gpu.GpuQualityPreset;
import io.github.hardwarebenchmark.java.gpu.GpuResolution;
import io.github.hardwarebenchmark.java.gpu.GpuTestOptions;
import io.github.hardwarebenchmark.java.report.ReportStore;
import io.github.hardwarebenchmark.java.run.BenchmarkPlatform;
import io.github.hardwarebenchmark.java.run.BenchmarkProgress;
import io.github.hardwarebenchmark.java.run.BenchmarkRequest;
import io.github.hardwarebenchmark.java.run.BenchmarkRun;
import io.github.hardwarebenchmark.java.run.CategoryScore;
import io.github.hardwarebenchmark.java.run.RunSession;
import io.github.hardwarebenchmark.java.scoring.ScoringModel;
import io.github.hardwarebenchmark.java.storage.StorageSession;
import io.github.hardwarebenchmark.java.storage.StorageTestOptions;
import io.github.hardwarebenchmark.java.ui.AppStrings;
import io.github.hardwarebenchmark.java.ui.Format;
import io.github.hardwarebenchmark.java.ui.Texts;

import java.awt.BorderLayout;
import java.awt.Color;
import java.awt.Component;
import java.awt.Desktop;
import java.awt.Dimension;
import java.awt.FlowLayout;
import java.awt.Font;
import java.awt.GridBagConstraints;
import java.awt.GridBagLayout;
import java.awt.Insets;
import java.awt.Rectangle;
import java.awt.event.WindowAdapter;
import java.awt.event.WindowEvent;
import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.OutputStream;
import java.text.DateFormat;
import java.util.ArrayList;
import java.util.Date;
import java.util.EnumMap;
import java.util.EnumSet;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.Set;
import javax.swing.BorderFactory;
import javax.swing.ButtonGroup;
import javax.swing.DefaultListModel;
import javax.swing.JButton;
import javax.swing.JCheckBox;
import javax.swing.JComboBox;
import javax.swing.JComponent;
import javax.swing.JDialog;
import javax.swing.JFileChooser;
import javax.swing.JFrame;
import javax.swing.JLabel;
import javax.swing.JList;
import javax.swing.JOptionPane;
import javax.swing.JPanel;
import javax.swing.JProgressBar;
import javax.swing.JRadioButton;
import javax.swing.JScrollPane;
import javax.swing.JTextArea;
import javax.swing.ListSelectionModel;
import javax.swing.Scrollable;
import javax.swing.SwingConstants;
import javax.swing.SwingUtilities;
import javax.swing.UIManager;
import javax.swing.border.EmptyBorder;

/**
 * The window: run options, progress, and the result of the last run with its saved report, as the Android screen.
 * The run itself lives in a {@link RunSession}; every method runs on the Swing event thread.
 */
public final class DesktopApp implements RunSession.Listener {
    private static final Color WARNING_COLOR = new Color(0xD0, 0x60, 0x00);
    private static final int ROW_GAP = 8;
    private static final Color ACCENT = new Color(0x1E, 0x6F, 0xD9);
    private static final ScoreKind[] SCORE_ORDER = {
        ScoreKind.Overall, ScoreKind.Cpu, ScoreKind.CpuSingleCore, ScoreKind.CpuMultiCore,
        ScoreKind.Gpu, ScoreKind.GpuCompute, ScoreKind.Memory, ScoreKind.Storage,
    };
    private static final BenchmarkMode[] MODES = {BenchmarkMode.Quick, BenchmarkMode.Standard, BenchmarkMode.Extended};
    private static final String[] LANGUAGES = {"system", "en", "pt-BR"};

    private final JFrame frame = new JFrame("HardwareBenchmark Java");
    private final RunSession session;
    private final DesktopSettings settings;
    private final String languageOverride;
    private Locale locale;
    private Texts texts;
    private AppStrings strings;
    private boolean closeWhenFinished;

    private JScrollPane scroll;
    private JTextArea deviceText;
    private final Map<BenchmarkMode, JRadioButton> modeButtons = new EnumMap<>(BenchmarkMode.class);
    private JTextArea modeHint;
    private final Map<BenchmarkCategory, JCheckBox> categoryBoxes = new EnumMap<>(BenchmarkCategory.class);
    private JComboBox<String> presetBox;
    private JComboBox<String> resolutionBox;
    private JComboBox<String> apiBox;
    private JComboBox<String> languageBox;
    private JTextArea storageText;
    private JButton chooseFolderButton;
    private JButton defaultFolderButton;
    private JCheckBox directIoBox;
    private String storageFolder;
    private JButton startButton;
    private JButton cancelButton;
    private JButton savedReportsButton;
    private Column progressSection;
    private JProgressBar progressBar;
    private JLabel progressTitle;
    private JLabel progressDetail;
    private Column resultsSection;

    private DesktopApp(Cli.Globals globals) {
        settings = DesktopSettings.load(DesktopServices.dataDirectory());
        languageOverride = globals.language;
        session = new RunSession(new SessionHost(globals.verbose), SwingUtilities::invokeLater);
    }

    /** Opens the window (the services are installed first: LWJGL must be configured before its first use). */
    public static void launch(Cli.Globals globals) {
        prepare(globals);
        SwingUtilities.invokeLater(() -> show(globals));
    }

    static void prepare(Cli.Globals globals) {
        if (globals.dataDirectory != null) {
            DesktopServices.setDataDirectory(new File(globals.dataDirectory));
        }
        DesktopServices.initialize();
    }

    /** Creates and shows the window; on the event thread, after {@link #prepare}. */
    static DesktopApp show(Cli.Globals globals) {
        FlatLightLaf.setup();
        DesktopApp app = new DesktopApp(globals);
        app.open();
        return app;
    }

    RunSession session() {
        return session;
    }

    JFrame frame() {
        return frame;
    }

    private void open() {
        loadTexts();
        frame.setDefaultCloseOperation(JFrame.DO_NOTHING_ON_CLOSE);
        frame.addWindowListener(new WindowAdapter() {
            @Override
            public void windowClosing(WindowEvent event) {
                close();
            }
        });
        frame.setContentPane(buildContent());
        restoreOptions();
        frame.setMinimumSize(new Dimension(560, 520));
        frame.setSize(820, 940);
        frame.setLocationRelativeTo(null);
        session.attach(this);
        render();
        frame.setVisible(true);
        session.loadDevice();
    }

    /** A run is cancelled first, so that its workers stop and its test files are deleted. */
    private void close() {
        if (session.isRunning()) {
            closeWhenFinished = true;
            session.cancel();
            return;
        }
        frame.dispose();
        System.exit(0);
    }

    private void loadTexts() {
        String language = languageOverride != null ? languageOverride : settings.get("language");
        locale = language == null || language.equals("system") ? Locale.getDefault() : Locale.forLanguageTag(language);
        try {
            texts = Texts.load(locale);
        } catch (IOException ex) {
            throw new IllegalStateException("The localization files are missing.", ex);
        }
        strings = AppStrings.of(AppStrings.Platform.DESKTOP, locale);
    }

    @Override
    public void onSessionEvent(RunSession.Event event) {
        switch (event) {
            case PROGRESS:
                renderProgress();
                break;
            case DEVICE:
                renderDevice();
                break;
            case FINISHED:
                if (closeWhenFinished) {
                    frame.dispose();
                    System.exit(0);
                    return;
                }
                render();
                if (resultsSection.isVisible()) {
                    SwingUtilities.invokeLater(() -> resultsSection.scrollRectToVisible(new Rectangle(0, 0, 1, resultsSection.getHeight())));
                }
                break;
            default:
                render();
                break;
        }
    }

    // ---------------------------------------------------------------- layout

    private JComponent buildContent() {
        modeButtons.clear();
        categoryBoxes.clear();
        Column root = new Column();
        root.setBorder(new EmptyBorder(16, 20, 20, 20));

        JPanel header = new JPanel(new BorderLayout(12, 0));
        header.setOpaque(false);
        JLabel title = new JLabel(strings.get("app_name"));
        title.setFont(title.getFont().deriveFont(Font.BOLD, title.getFont().getSize2D() * 1.8f));
        header.add(title, BorderLayout.WEST);
        JPanel language = new JPanel(new FlowLayout(FlowLayout.RIGHT, 6, 0));
        language.setOpaque(false);
        language.add(new JLabel(strings.get("language")));
        languageBox = new JComboBox<>(new String[] {strings.get("language_system"), "English", "Português (Brasil)"});
        String current = settings.get("language");
        for (int i = 0; i < LANGUAGES.length; i++) {
            if (LANGUAGES[i].equals(current == null ? "system" : current)) {
                languageBox.setSelectedIndex(i);
            }
        }
        languageBox.setEnabled(languageOverride == null);
        languageBox.addActionListener(event -> changeLanguage(LANGUAGES[languageBox.getSelectedIndex()]));
        language.add(languageBox);
        header.add(language, BorderLayout.EAST);
        root.stack(header, 0);
        root.stack(caption(strings.get("subtitle")), 4);
        deviceText = wrap(strings.get("device_loading"));
        root.stack(deviceText, 12);
        RuntimeDescription runtime = DesktopServices.platform().runtime();
        if (!runtime.isOptimizedBuild) {
            JTextArea warning = wrap(texts.message(runtime.unoptimizedWarning));
            warning.setForeground(WARNING_COLOR);
            root.stack(warning, 8);
        }

        root.stack(header(strings.get("section_mode")), 20);
        JPanel modes = row();
        ButtonGroup group = new ButtonGroup();
        for (BenchmarkMode mode : MODES) {
            JRadioButton button = new JRadioButton(texts.mode(mode));
            button.addActionListener(event -> renderModeHint());
            group.add(button);
            modes.add(button);
            modeButtons.put(mode, button);
        }
        root.stack(modes, 4);
        modeHint = caption("");
        root.stack(modeHint, 2);

        root.stack(header(strings.get("section_categories")), 20);
        JPanel categories = row();
        for (BenchmarkCategory category : BenchmarkCategory.values()) {
            JCheckBox box = new JCheckBox(texts.category(category));
            box.addActionListener(event -> renderInputs());
            categories.add(box);
            categoryBoxes.put(category, box);
        }
        root.stack(categories, 4);

        root.stack(header(strings.get("section_gpu")), 20);
        JPanel gpu = new JPanel(new GridBagLayout());
        gpu.setOpaque(false);
        List<String> presets = new ArrayList<>();
        for (GpuQualityPreset preset : GpuQualityPreset.values()) {
            presets.add(texts.preset(preset));
        }
        presetBox = new JComboBox<>(presets.toArray(new String[0]));
        List<String> resolutions = new ArrayList<>();
        for (GpuResolution resolution : GpuResolution.values()) {
            resolutions.add(resolution.label + " (" + resolution.width + "×" + resolution.height + ")");
        }
        resolutionBox = new JComboBox<>(resolutions.toArray(new String[0]));
        apiBox = new JComboBox<>(new String[] {strings.get("gpu_api_auto"), GpuApi.OpenGL.displayName(), GpuApi.OpenGLES.displayName()});
        formRow(gpu, 0, strings.get("gpu_preset"), presetBox);
        formRow(gpu, 1, strings.get("gpu_resolution"), resolutionBox);
        formRow(gpu, 2, strings.get("gpu_api"), apiBox);
        root.stack(gpu, 4);

        root.stack(header(strings.get("section_storage")), 20);
        storageText = wrap("");
        root.stack(storageText, 4);
        JPanel folderButtons = row();
        chooseFolderButton = new JButton(strings.get("storage_choose"));
        chooseFolderButton.addActionListener(event -> chooseStorageFolder());
        defaultFolderButton = new JButton(strings.get("storage_reset"));
        defaultFolderButton.addActionListener(event -> {
            storageFolder = null;
            renderStorage();
        });
        folderButtons.add(chooseFolderButton);
        folderButtons.add(defaultFolderButton);
        root.stack(folderButtons, 4);
        directIoBox = new JCheckBox(strings.get("storage_direct_io"));
        root.stack(directIoBox, 2);

        JPanel buttons = row();
        startButton = new JButton(strings.get("start"));
        startButton.setFont(startButton.getFont().deriveFont(Font.BOLD));
        startButton.addActionListener(event -> startRun());
        cancelButton = new JButton(strings.get("cancel"));
        cancelButton.addActionListener(event -> session.cancel());
        savedReportsButton = new JButton(strings.get("saved_reports"));
        savedReportsButton.addActionListener(event -> showSavedReports());
        buttons.add(startButton);
        buttons.add(cancelButton);
        buttons.add(savedReportsButton);
        root.stack(buttons, 20);

        progressSection = new Column();
        progressBar = new JProgressBar(0, 1000);
        progressSection.stack(progressBar, 0);
        progressTitle = new JLabel(" ");
        progressTitle.setFont(progressTitle.getFont().deriveFont(Font.BOLD));
        progressSection.stack(progressTitle, 8);
        progressDetail = new JLabel(" ");
        progressSection.stack(progressDetail, 2);
        progressSection.stack(caption(strings.get("keep_foreground")), 8);
        root.stack(progressSection, 16);

        resultsSection = new Column();
        root.stack(resultsSection, 8);
        root.finish();

        scroll = new JScrollPane(root);
        scroll.setBorder(null);
        scroll.getVerticalScrollBar().setUnitIncrement(24);
        return scroll;
    }

    private void changeLanguage(String language) {
        String current = settings.get("language");
        if (language.equals(current == null ? "system" : current)) {
            return;
        }
        saveOptions();
        settings.set("language", language);
        settings.save();
        loadTexts();
        frame.setContentPane(buildContent());
        restoreOptions();
        render();
        frame.revalidate();
        frame.repaint();
    }

    // ---------------------------------------------------------------- options

    private void restoreOptions() {
        modeButtons.get(settings.getEnum("mode", BenchmarkMode.class, BenchmarkMode.Standard)).setSelected(true);
        for (Map.Entry<BenchmarkCategory, JCheckBox> entry : categoryBoxes.entrySet()) {
            entry.getValue().setSelected(settings.getBoolean("category." + entry.getKey().name(), true));
        }
        GpuTestOptions defaults = GpuTestOptions.defaults();
        presetBox.setSelectedIndex(settings.getEnum("gpu.preset", GpuQualityPreset.class, defaults.preset).ordinal());
        resolutionBox.setSelectedIndex(settings.getEnum("gpu.resolution", GpuResolution.class, defaults.resolution).ordinal());
        GpuApi api;
        try {
            api = GpuApi.parse(settings.get("gpu.api"));
        } catch (IllegalArgumentException ex) {
            api = null;
        }
        apiBox.setSelectedIndex(api == null ? 0 : api == GpuApi.OpenGL ? 1 : 2);
        String folder = settings.get("storage.folder");
        storageFolder = folder != null && new File(folder).isDirectory() ? folder : null;
        directIoBox.setSelected(settings.getBoolean("storage.directIo", true));
        renderModeHint();
        renderStorage();
    }

    private void saveOptions() {
        if (modeButtons.isEmpty()) {
            return;
        }
        settings.set("mode", selectedMode().name());
        for (Map.Entry<BenchmarkCategory, JCheckBox> entry : categoryBoxes.entrySet()) {
            settings.set("category." + entry.getKey().name(), entry.getValue().isSelected());
        }
        settings.set("gpu.preset", GpuQualityPreset.values()[presetBox.getSelectedIndex()].name());
        settings.set("gpu.resolution", GpuResolution.values()[resolutionBox.getSelectedIndex()].name());
        GpuApi api = selectedApi();
        settings.set("gpu.api", api == null ? "auto" : api.displayName());
        settings.set("storage.folder", storageFolder);
        settings.set("storage.directIo", directIoBox.isSelected());
        settings.save();
    }

    private BenchmarkMode selectedMode() {
        for (Map.Entry<BenchmarkMode, JRadioButton> entry : modeButtons.entrySet()) {
            if (entry.getValue().isSelected()) {
                return entry.getKey();
            }
        }
        return BenchmarkMode.Standard;
    }

    private GpuApi selectedApi() {
        switch (apiBox.getSelectedIndex()) {
            case 1:
                return GpuApi.OpenGL;
            case 2:
                return GpuApi.OpenGLES;
            default:
                return null;
        }
    }

    private void chooseStorageFolder() {
        JFileChooser chooser = new JFileChooser(storageFolder != null ? new File(storageFolder) : null);
        chooser.setFileSelectionMode(JFileChooser.DIRECTORIES_ONLY);
        chooser.setDialogTitle(texts.get("storage.pickFolder", strings.get("storage_folder")));
        if (chooser.showOpenDialog(frame) == JFileChooser.APPROVE_OPTION && chooser.getSelectedFile() != null) {
            storageFolder = chooser.getSelectedFile().getAbsolutePath();
            renderStorage();
        }
    }

    private void startRun() {
        Set<BenchmarkCategory> categories = EnumSet.noneOf(BenchmarkCategory.class);
        for (Map.Entry<BenchmarkCategory, JCheckBox> entry : categoryBoxes.entrySet()) {
            if (entry.getValue().isSelected()) {
                categories.add(entry.getKey());
            }
        }
        if (categories.isEmpty()) {
            JOptionPane.showMessageDialog(frame, strings.get("select_category"), strings.get("app_name"), JOptionPane.INFORMATION_MESSAGE);
            return;
        }
        if (storageFolder != null && !new File(storageFolder).isDirectory()) {
            storageFolder = null;
            renderStorage();
        }
        saveOptions();
        GpuTestOptions gpu = new GpuTestOptions(GpuQualityPreset.values()[presetBox.getSelectedIndex()],
                GpuResolution.values()[resolutionBox.getSelectedIndex()], false, selectedApi());
        BenchmarkRequest request = new BenchmarkRequest(categories, selectedMode(), gpu,
                new StorageTestOptions(storageFolder, null, directIoBox.isSelected()), null, null, null);
        session.start(request);
    }

    // ---------------------------------------------------------------- rendering

    private void render() {
        renderInputs();
        renderDevice();
        renderProgress();
        renderResults();
        frame.getContentPane().revalidate();
        frame.getContentPane().repaint();
    }

    private void renderInputs() {
        boolean idle = !session.isRunning();
        for (JRadioButton button : modeButtons.values()) {
            button.setEnabled(idle);
        }
        for (JCheckBox box : categoryBoxes.values()) {
            box.setEnabled(idle);
        }
        boolean gpu = categoryBoxes.get(BenchmarkCategory.Gpu).isSelected();
        presetBox.setEnabled(idle && gpu);
        resolutionBox.setEnabled(idle && gpu);
        apiBox.setEnabled(idle && gpu);
        boolean storage = categoryBoxes.get(BenchmarkCategory.Storage).isSelected();
        chooseFolderButton.setEnabled(idle && storage);
        defaultFolderButton.setEnabled(idle && storage && storageFolder != null);
        directIoBox.setEnabled(idle && storage);
        languageBox.setEnabled(idle && languageOverride == null);
        startButton.setEnabled(idle);
        savedReportsButton.setEnabled(idle);
        cancelButton.setEnabled(session.isRunning() && !session.isCancelling());
        cancelButton.setText(session.isCancelling() ? strings.get("cancelling") : strings.get("cancel"));
    }

    private void renderModeHint() {
        switch (selectedMode()) {
            case Quick:
                modeHint.setText(strings.get("mode_hint_quick"));
                break;
            case Extended:
                modeHint.setText(strings.get("mode_hint_extended"));
                break;
            default:
                modeHint.setText(strings.get("mode_hint_standard"));
                break;
        }
    }

    /** The folder the storage tests will write in, with the free space of its volume. */
    private void renderStorage() {
        DesktopPlatform platform = DesktopServices.platform();
        File folder = storageFolder != null
                ? new File(new File(storageFolder), StorageSession.CUSTOM_FOLDER_NAME)
                : new File(platform.storageRoot(), StorageSession.FOLDER_NAME);
        String label = storageFolder != null ? storageFolder : strings.get("storage_default");
        StringBuilder text = new StringBuilder(strings.get("storage_folder")).append(": ").append(label);
        File existing = folder;
        while (existing != null && !existing.isDirectory()) {
            existing = existing.getParentFile();
        }
        if (existing != null && existing.getTotalSpace() > 0) {
            String type = platform.storageIo().fileSystemType(existing);
            //noinspection UsableSpace
            String free = texts.get("storage.free", "{0} free of {1} ({2})")
                    .replace("{0}", Format.bytes(existing.getUsableSpace(), locale))
                    .replace("{1}", Format.bytes(existing.getTotalSpace(), locale))
                    .replace("{2}", type != null ? type : "?");
            text.append("\n").append(free);
        }
        text.append("\n").append(folder.getAbsolutePath());
        storageText.setText(text.toString());
        if (defaultFolderButton != null) {
            defaultFolderButton.setEnabled(!session.isRunning() && storageFolder != null && categoryBoxes.get(BenchmarkCategory.Storage).isSelected());
        }
    }

    private void renderDevice() {
        HardwareSnapshot device = session.device();
        if (device == null) {
            deviceText.setText(session.isDeviceReady() ? strings.get("device_unavailable") : strings.get("device_loading"));
            return;
        }
        List<String> lines = new ArrayList<>();
        String name = DeviceIdentity.defaultName(device);
        // Without a system model (a self-built PC, a VM) the name falls back to the CPU model: show it once.
        if (device.cpu.model == null || !name.equals(device.cpu.model.trim())) {
            lines.add(name);
        }
        StringBuilder cpu = new StringBuilder();
        if (device.cpu.model != null && !device.cpu.model.isEmpty()) {
            cpu.append(device.cpu.model).append(" · ");
        }
        cpu.append(device.cpu.logicalProcessors).append(" threads");
        if (device.cpu.maxFrequencyMHz != null) {
            cpu.append(" · ").append(Format.number(device.cpu.maxFrequencyMHz / 1000, 2, locale)).append(" GHz");
        }
        lines.add(cpu.toString());
        List<String> gpus = new ArrayList<>();
        for (HardwareSnapshot.GpuInfo gpu : device.gpus) {
            if (gpu.name != null && !gpu.name.isEmpty()) {
                gpus.add(gpu.name);
            }
        }
        StringBuilder system = new StringBuilder();
        if (!gpus.isEmpty()) {
            system.append(String.join(", ", gpus)).append(" · ");
        }
        if (device.memory.totalBytes != null) {
            system.append(Format.bytes(device.memory.totalBytes, locale)).append(" RAM · ");
        }
        system.append(device.system.osDescription());
        lines.add(system.toString());
        lines.add(DesktopServices.platform().runtime().frameworkDescription);
        deviceText.setText(String.join("\n", lines));
    }

    private void renderProgress() {
        if (!session.isRunning()) {
            progressSection.setVisible(false);
            return;
        }
        progressSection.setVisible(true);
        BenchmarkProgress progress = session.progress();
        if (progress == null) {
            progressBar.setIndeterminate(true);
            progressTitle.setText(session.isCancelling() ? strings.get("cancelling") : strings.get("preparing"));
            progressDetail.setText(" ");
            return;
        }
        progressBar.setIndeterminate(false);
        progressBar.setValue((int) Math.round(Math.max(0, Math.min(1, progress.overallFraction)) * 1000));
        String title;
        if (session.isCancelling()) {
            title = strings.get("cancelling");
        } else if (progress.phase == BenchmarkProgress.Phase.Running && progress.currentTestId != null) {
            title = strings.format("progress_test", progress.testIndex, progress.testCount,
                    texts.testName(progress.currentTestId, progress.currentTestName));
        } else if (progress.phase == BenchmarkProgress.Phase.Preparing) {
            title = strings.get("preparing");
        } else {
            title = strings.get("finishing");
        }
        progressTitle.setText(title);
        progressDetail.setText(progress.remainingSeconds != null
                ? strings.format("progress_time", Format.duration(progress.elapsedSeconds), Format.duration(progress.remainingSeconds))
                : strings.format("progress_elapsed", Format.duration(progress.elapsedSeconds)));
    }

    private void renderResults() {
        resultsSection.removeAll();
        BenchmarkRun run = session.lastRun();
        String failure = session.failure();
        if (session.isRunning() || (run == null && failure == null)) {
            resultsSection.setVisible(false);
            return;
        }
        Column results = resultsSection;
        results.setVisible(true);
        results.stack(header(strings.get("results")), 12);
        if (failure != null) {
            JTextArea error = wrap(strings.format("run_failed", failure));
            error.setForeground(WARNING_COLOR);
            results.stack(error, 4);
        }
        if (run != null) {
            renderRun(results, run);
        }
        results.finish();
    }

    private void renderRun(Column results, BenchmarkRun run) {
        String when = DateFormat.getDateTimeInstance(DateFormat.SHORT, DateFormat.SHORT, locale).format(new Date(run.startedAtMillis));
        results.stack(wrap(texts.status(run.status) + " · " + texts.mode(run.mode) + " · " + when + " · "
                + Format.duration(run.durationTicks() / 1e7)), 4);
        if (run.statusMessage != null) {
            results.stack(caption(texts.message(run.statusMessage)), 2);
        }

        Column scores = new Column();
        scores.setBorder(BorderFactory.createCompoundBorder(BorderFactory.createLineBorder(new Color(0x88, 0x88, 0x88, 0x55), 1, true),
                new EmptyBorder(8, 12, 8, 12)));
        int shown = 0;
        for (ScoreKind kind : SCORE_ORDER) {
            CategoryScore score = run.score(kind);
            if (score == null) {
                continue;
            }
            shown++;
            boolean overall = kind == ScoreKind.Overall;
            JPanel line = new JPanel(new BorderLayout());
            line.setOpaque(false);
            JLabel label = new JLabel(texts.score(kind));
            JLabel value = new JLabel(Format.number(score.value, 0, locale), SwingConstants.RIGHT);
            float size = label.getFont().getSize2D() * (overall ? 1.5f : 1.1f);
            label.setFont(label.getFont().deriveFont(overall ? Font.BOLD : Font.PLAIN, size));
            value.setFont(value.getFont().deriveFont(Font.BOLD, size));
            line.add(label, BorderLayout.WEST);
            line.add(value, BorderLayout.EAST);
            scores.stack(line, 4);
            if (score.isPartial) {
                scores.stack(caption(texts.partial(score.componentsIncluded, score.componentsExpected)), 0);
            }
        }
        scores.finish();
        if (shown > 0) {
            results.stack(scores, 8);
            results.stack(caption(strings.get("scores_comparable")), 4);
        } else {
            results.stack(wrap(strings.get("no_scores")), 8);
        }

        if (!run.conditions.warnings.isEmpty()) {
            results.stack(header(strings.get("warnings")), 16);
            for (String warning : run.conditions.warnings) {
                results.stack(wrap("• " + texts.message(warning)), 2);
            }
        }

        results.stack(header(strings.get("tests")), 16);
        for (TestResult test : run.tests) {
            results.stack(testRow(test), 6);
        }

        File report = session.lastReport();
        String saveFailure = session.saveFailure();
        if (saveFailure != null) {
            JTextArea error = wrap(strings.format("save_failed", saveFailure));
            error.setForeground(WARNING_COLOR);
            results.stack(error, 16);
        }
        if (report != null) {
            results.stack(caption(strings.format("saved_as", report.getName())), 16);
            JPanel actions = row();
            JButton export = new JButton(strings.get("export"));
            export.addActionListener(event -> export(report));
            JButton folder = new JButton(strings.get("open_folder"));
            folder.addActionListener(event -> openFolder(report.getParentFile()));
            folder.setEnabled(canOpenFolders());
            actions.add(export);
            actions.add(folder);
            results.stack(actions, 4);
        }
    }

    private JComponent testRow(TestResult test) {
        Column row = new Column();
        JLabel name = new JLabel(texts.testName(test.definition.id, test.definition.name));
        name.setFont(name.getFont().deriveFont(Font.BOLD));
        row.stack(name, 0);
        String detail;
        if (test.outcome == TestOutcome.Completed) {
            StringBuilder builder = new StringBuilder();
            builder.append(Format.measurement(test.value(), locale)).append(' ').append(test.definition.unit);
            if (test.score != null) {
                builder.append(" · ").append(strings.format("test_score", Format.number(test.score, 0, locale)));
            }
            if (test.validation == ValidationStatus.Failed) {
                builder.append(" · ").append(texts.validation(test.validation));
                if (test.validationMessage != null) {
                    builder.append(": ").append(texts.message(test.validationMessage));
                }
            }
            detail = builder.toString();
        } else {
            detail = texts.outcome(test.outcome) + (test.outcomeMessage != null ? ": " + texts.message(test.outcomeMessage) : "");
        }
        JTextArea detailView = wrap(detail);
        if (test.outcome == TestOutcome.Failed || test.validation == ValidationStatus.Failed) {
            detailView.setForeground(WARNING_COLOR);
        }
        row.stack(detailView, 0);
        for (String warning : test.warnings) {
            row.stack(caption("• " + texts.message(warning)), 0);
        }
        row.finish();
        return row;
    }

    // ---------------------------------------------------------------- reports

    private void showSavedReports() {
        ReportStore store = DesktopServices.reports();
        List<File> files = store.list();
        if (files.isEmpty()) {
            JOptionPane.showMessageDialog(frame, strings.get("no_saved_reports"), strings.get("saved_reports"), JOptionPane.INFORMATION_MESSAGE);
            return;
        }
        DefaultListModel<String> names = new DefaultListModel<>();
        for (File file : files) {
            names.addElement(file.getName());
        }
        JList<String> list = new JList<>(names);
        list.setSelectionMode(ListSelectionModel.SINGLE_SELECTION);
        list.setSelectedIndex(0);
        JDialog dialog = new JDialog(frame, strings.get("saved_reports"), true);
        JPanel content = new JPanel(new BorderLayout(0, 8));
        content.setBorder(new EmptyBorder(12, 12, 12, 12));
        content.add(new JScrollPane(list), BorderLayout.CENTER);
        JPanel buttons = new JPanel(new FlowLayout(FlowLayout.RIGHT, 6, 0));
        JButton export = new JButton(strings.get("export"));
        export.addActionListener(event -> {
            int index = list.getSelectedIndex();
            if (index >= 0) {
                export(files.get(index));
            }
        });
        JButton folder = new JButton(strings.get("open_folder"));
        folder.setEnabled(canOpenFolders());
        folder.addActionListener(event -> openFolder(files.get(0).getParentFile()));
        JButton close = new JButton(strings.get("close"));
        close.addActionListener(event -> dialog.dispose());
        buttons.add(export);
        buttons.add(folder);
        buttons.add(close);
        content.add(buttons, BorderLayout.SOUTH);
        dialog.setContentPane(content);
        dialog.setSize(520, 360);
        dialog.setLocationRelativeTo(frame);
        dialog.setVisible(true);
    }

    /** Save as…: a copy of the saved report wherever the user chooses. */
    private void export(File report) {
        JFileChooser chooser = new JFileChooser();
        chooser.setDialogTitle(texts.get("export.title", strings.get("export")));
        chooser.setSelectedFile(new File(report.getName()));
        if (chooser.showSaveDialog(frame) != JFileChooser.APPROVE_OPTION || chooser.getSelectedFile() == null) {
            return;
        }
        File target = chooser.getSelectedFile();
        if (!target.getName().toLowerCase(Locale.ROOT).endsWith(".json")) {
            target = new File(target.getParentFile(), target.getName() + ".json");
        }
        File destination = target;
        new Thread(() -> {
            String error = null;
            try (OutputStream out = new FileOutputStream(destination)) {
                ReportStore.copy(report, out);
            } catch (IOException | RuntimeException ex) {
                error = RunSession.describe(ex);
            }
            String message = error == null ? strings.get("export_done") : strings.format("save_failed", error);
            int type = error == null ? JOptionPane.INFORMATION_MESSAGE : JOptionPane.WARNING_MESSAGE;
            SwingUtilities.invokeLater(() -> JOptionPane.showMessageDialog(frame, message, strings.get("export"), type));
        }, "hb-export").start();
    }

    private static boolean canOpenFolders() {
        return Desktop.isDesktopSupported() && Desktop.getDesktop().isSupported(Desktop.Action.OPEN);
    }

    private void openFolder(File folder) {
        try {
            Desktop.getDesktop().open(folder);
        } catch (IOException | RuntimeException ex) {
            JOptionPane.showMessageDialog(frame, strings.get("no_app"), strings.get("open_folder"), JOptionPane.WARNING_MESSAGE);
        }
    }

    // ---------------------------------------------------------------- widgets

    private static JTextArea wrap(String text) {
        JTextArea area = new JTextArea(text);
        area.setEditable(false);
        area.setLineWrap(true);
        area.setWrapStyleWord(true);
        area.setOpaque(false);
        area.setBorder(null);
        area.setFocusable(false);
        area.setFont(UIManager.getFont("Label.font"));
        area.setForeground(UIManager.getColor("Label.foreground"));
        return area;
    }

    private static JTextArea caption(String text) {
        JTextArea area = wrap(text);
        area.setFont(area.getFont().deriveFont(area.getFont().getSize2D() * 0.92f));
        area.setForeground(UIManager.getColor("Label.disabledForeground"));
        return area;
    }

    private static JLabel header(String text) {
        JLabel label = new JLabel(text);
        label.setFont(label.getFont().deriveFont(Font.BOLD, label.getFont().getSize2D() * 1.3f));
        label.setForeground(ACCENT);
        return label;
    }

    private static JPanel row() {
        JPanel panel = new JPanel(new FlowLayout(FlowLayout.LEADING, ROW_GAP, 0));
        panel.setOpaque(false);
        // FlowLayout also puts the gap before the first component: pull the row back so that it lines up with the text.
        panel.setBorder(new EmptyBorder(0, -ROW_GAP, 0, 0));
        return panel;
    }

    private static void formRow(JPanel form, int row, String label, Component field) {
        GridBagConstraints left = new GridBagConstraints();
        left.gridx = 0;
        left.gridy = row;
        left.anchor = GridBagConstraints.WEST;
        left.insets = new Insets(2, 0, 2, 12);
        form.add(new JLabel(label), left);
        GridBagConstraints right = new GridBagConstraints();
        right.gridx = 1;
        right.gridy = row;
        right.anchor = GridBagConstraints.WEST;
        right.weightx = 1; // the field column takes the spare width, so the form stays on the left
        right.insets = new Insets(2, 0, 2, 0);
        form.add(field, right);
    }

    /** A vertical stack that fills the width of its scroll pane (so that text wraps), top-aligned. */
    private static final class Column extends JPanel implements Scrollable {
        private static final long serialVersionUID = 1L;
        private int rows;

        Column() {
            super(new GridBagLayout());
            setOpaque(false);
        }

        void stack(Component component, int topGap) {
            GridBagConstraints constraints = new GridBagConstraints();
            constraints.gridx = 0;
            constraints.gridy = rows++;
            constraints.weightx = 1;
            constraints.fill = GridBagConstraints.HORIZONTAL;
            constraints.anchor = GridBagConstraints.NORTHWEST;
            constraints.insets = new Insets(topGap, 0, 0, 0);
            add(component, constraints);
        }

        /** Pushes the rows to the top. */
        void finish() {
            GridBagConstraints filler = new GridBagConstraints();
            filler.gridx = 0;
            filler.gridy = rows++;
            filler.weighty = 1;
            JPanel glue = new JPanel();
            glue.setOpaque(false);
            add(glue, filler);
        }

        @Override
        public void removeAll() {
            super.removeAll();
            rows = 0;
        }

        @Override
        public Dimension getPreferredScrollableViewportSize() {
            return getPreferredSize();
        }

        @Override
        public int getScrollableUnitIncrement(Rectangle visibleRect, int orientation, int direction) {
            return 24;
        }

        @Override
        public int getScrollableBlockIncrement(Rectangle visibleRect, int orientation, int direction) {
            return Math.max(24, visibleRect.height - 48);
        }

        @Override
        public boolean getScrollableTracksViewportWidth() {
            return true;
        }

        @Override
        public boolean getScrollableTracksViewportHeight() {
            return false;
        }
    }

    /** The session's link to the services: runs on its worker threads. */
    private static final class SessionHost implements RunSession.Host {
        private final boolean verbose;

        SessionHost(boolean verbose) {
            this.verbose = verbose;
        }

        @Override
        public BenchmarkPlatform platform() {
            return DesktopServices.platform();
        }

        @Override
        public ScoringModel scoring() throws IOException {
            return DesktopServices.scoring();
        }

        @Override
        public File save(BenchmarkRun run) throws IOException {
            return DesktopServices.reports().save(run, DesktopServices.generator());
        }

        @Override
        public void log(String message) {
            if (verbose) {
                System.err.println(message);
            }
        }

        @Override
        public void logError(String message, Throwable error) {
            System.err.println(message + " " + error);
            if (verbose) {
                error.printStackTrace();
            }
        }
    }
}
