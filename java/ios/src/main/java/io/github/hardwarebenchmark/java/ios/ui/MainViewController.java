package io.github.hardwarebenchmark.java.ios.ui;

import io.github.hardwarebenchmark.java.core.BenchmarkCategory;
import io.github.hardwarebenchmark.java.core.BenchmarkMode;
import io.github.hardwarebenchmark.java.core.ScoreKind;
import io.github.hardwarebenchmark.java.core.TestOutcome;
import io.github.hardwarebenchmark.java.core.TestResult;
import io.github.hardwarebenchmark.java.core.ValidationStatus;
import io.github.hardwarebenchmark.java.device.DeviceIdentity;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot;
import io.github.hardwarebenchmark.java.gpu.GpuTestOptions;
import io.github.hardwarebenchmark.java.ios.IosPlatform;
import io.github.hardwarebenchmark.java.ios.IosServices;
import io.github.hardwarebenchmark.java.ios.IosSettings;
import io.github.hardwarebenchmark.java.run.BenchmarkProgress;
import io.github.hardwarebenchmark.java.run.BenchmarkRequest;
import io.github.hardwarebenchmark.java.run.BenchmarkRun;
import io.github.hardwarebenchmark.java.run.CategoryScore;
import io.github.hardwarebenchmark.java.run.RunSession;
import io.github.hardwarebenchmark.java.storage.StorageSession;
import io.github.hardwarebenchmark.java.storage.StorageTestOptions;
import io.github.hardwarebenchmark.java.ui.AppStrings;
import io.github.hardwarebenchmark.java.ui.Format;
import io.github.hardwarebenchmark.java.ui.Texts;

import org.robovm.apple.coregraphics.CGRect;
import org.robovm.apple.uikit.UIAlertAction;
import org.robovm.apple.uikit.UIAlertActionStyle;
import org.robovm.apple.uikit.UIAlertController;
import org.robovm.apple.uikit.UIAlertControllerStyle;
import org.robovm.apple.uikit.UIApplication;
import org.robovm.apple.uikit.UIBarButtonItem;
import org.robovm.apple.uikit.UIBarButtonItemStyle;
import org.robovm.apple.uikit.UIButton;
import org.robovm.apple.uikit.UIButtonConfiguration;
import org.robovm.apple.uikit.UIColor;
import org.robovm.apple.uikit.UIFontTextStyle;
import org.robovm.apple.uikit.UILabel;
import org.robovm.apple.uikit.UILayoutGuide;
import org.robovm.apple.uikit.UIProgressView;
import org.robovm.apple.uikit.UIProgressViewStyle;
import org.robovm.apple.uikit.UIScrollView;
import org.robovm.apple.uikit.UISegmentedControl;
import org.robovm.apple.uikit.UIStackView;
import org.robovm.apple.uikit.UIStackViewAlignment;
import org.robovm.apple.uikit.UIStackViewDistribution;
import org.robovm.apple.uikit.UISwitch;
import org.robovm.apple.uikit.UIView;
import org.robovm.apple.uikit.UIViewController;

import java.io.File;
import java.io.IOException;
import java.text.DateFormat;
import java.util.ArrayList;
import java.util.Date;
import java.util.EnumMap;
import java.util.EnumSet;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.Set;

/**
 * The benchmark screen: run options, progress, and the result of the last run with its saved report, as the
 * Android and desktop screens. The run itself lives in the {@link RunSession}; every method runs on the main thread.
 */
public final class MainViewController extends UIViewController implements RunSession.Listener {
    private static final ScoreKind[] SCORE_ORDER = {
        ScoreKind.Overall, ScoreKind.Cpu, ScoreKind.CpuSingleCore, ScoreKind.CpuMultiCore,
        ScoreKind.Gpu, ScoreKind.GpuCompute, ScoreKind.Memory, ScoreKind.Storage,
    };
    private static final BenchmarkMode[] MODES = {BenchmarkMode.Quick, BenchmarkMode.Standard, BenchmarkMode.Extended};
    private static final BenchmarkCategory[] CATEGORIES = {
        BenchmarkCategory.Cpu, BenchmarkCategory.Gpu, BenchmarkCategory.Memory, BenchmarkCategory.Storage,
    };

    private final RunSession session;
    private final IosSettings settings;
    private final Locale locale;
    private final Texts texts;
    private final AppStrings strings;

    private final Map<BenchmarkCategory, UISwitch> categorySwitches = new EnumMap<>(BenchmarkCategory.class);
    private UIScrollView scroll;
    private UIStackView content;
    private UILabel deviceLabel;
    private UISegmentedControl modeControl;
    private UILabel modeHint;
    private UISwitch directIoSwitch;
    private UILabel storageLabel;
    private UIButton startButton;
    private UIButton cancelButton;
    private UIStackView progressCard;
    private UILabel progressTitle;
    private UILabel progressDetail;
    private UIProgressView progressBar;
    private UIStackView resultsSection;
    private UIBarButtonItem reportsItem;

    public MainViewController() {
        session = IosServices.session();
        settings = IosServices.settings();
        locale = IosServices.locale();
        try {
            texts = Texts.load(locale);
        } catch (IOException ex) {
            throw new IllegalStateException("The localization files are missing.", ex);
        }
        strings = AppStrings.of(AppStrings.Platform.IOS, locale);
    }

    @Override
    public void viewDidLoad() {
        super.viewDidLoad();
        setTitle(strings.get("app_name"));
        reportsItem = new UIBarButtonItem(strings.get("saved_reports"), UIBarButtonItemStyle.Plain, item -> showSavedReports());
        getNavigationItem().setRightBarButtonItem(reportsItem);
        buildContent();
        restoreOptions();
        session.attach(this);
        render();
        session.loadDevice();
    }

    @Override
    public void viewWillAppear(boolean animated) {
        super.viewWillAppear(animated);
        if (content != null) {
            render();
        }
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
                render();
                scrollToResults();
                break;
            default:
                render();
                break;
        }
    }

    // ---------------------------------------------------------------- layout

    private void buildContent() {
        UIView root = getView();
        root.setBackgroundColor(UIColor.systemGroupedBackground());
        scroll = new UIScrollView();
        scroll.setTranslatesAutoresizingMaskIntoConstraints(false);
        scroll.setAlwaysBounceVertical(true);
        root.addSubview(scroll);
        content = Views.vertical(12);
        content.setTranslatesAutoresizingMaskIntoConstraints(false);
        scroll.addSubview(content);

        // Vertical scrolling only; the column follows the safe area, up to a readable width on iPad.
        UILayoutGuide safe = root.getSafeAreaLayoutGuide();
        UILayoutGuide contentGuide = scroll.getContentLayoutGuide();
        UILayoutGuide frameGuide = scroll.getFrameLayoutGuide();
        Views.activate(
                scroll.getTopAnchor().equalTo(root.getTopAnchor()),
                scroll.getBottomAnchor().equalTo(root.getBottomAnchor()),
                scroll.getLeadingAnchor().equalTo(root.getLeadingAnchor()),
                scroll.getTrailingAnchor().equalTo(root.getTrailingAnchor()),
                content.getTopAnchor().equalTo(contentGuide.getTopAnchor(), 8),
                content.getBottomAnchor().equalTo(contentGuide.getBottomAnchor(), -24),
                contentGuide.getWidthAnchor().equalTo(frameGuide.getWidthAnchor(), 1, 0),
                content.getCenterXAnchor().equalTo(safe.getCenterXAnchor()),
                content.getWidthAnchor().lessThanOrEqualTo(680),
                Views.withPriority(content.getWidthAnchor().equalTo(safe.getWidthAnchor(), 1, -32), 999));

        content.addArrangedSubview(Views.caption(strings.get("subtitle")));

        deviceLabel = Views.body(strings.get("device_loading"));
        UIStackView deviceCard = Views.card(4);
        deviceCard.addArrangedSubview(deviceLabel);
        content.addArrangedSubview(deviceCard);

        content.addArrangedSubview(Views.header(strings.get("section_mode")));
        modeControl = new UISegmentedControl(texts.mode(MODES[0]), texts.mode(MODES[1]), texts.mode(MODES[2]));
        modeControl.addOnValueChangedListener(control -> {
            renderModeHint();
            saveOptions();
        });
        modeHint = Views.caption("");
        UIStackView modeCard = Views.card(8);
        modeCard.addArrangedSubview(modeControl);
        modeCard.addArrangedSubview(modeHint);
        content.addArrangedSubview(modeCard);

        content.addArrangedSubview(Views.header(strings.get("section_categories")));
        UIStackView categoryCard = Views.card(10);
        for (BenchmarkCategory category : CATEGORIES) {
            UISwitch toggle = new UISwitch();
            categorySwitches.put(category, toggle);
            categoryCard.addArrangedSubview(Views.switchRow(texts.category(category), toggle));
            if (category == BenchmarkCategory.Gpu) {
                // No Metal backend yet: the switch stays off and says why (the .NET iOS app's message).
                toggle.setOn(false);
                toggle.setEnabled(false);
                categoryCard.addArrangedSubview(Views.caption(texts.message(IosServices.METAL_MESSAGE)));
            } else {
                toggle.addOnValueChangedListener(control -> {
                    renderInputs();
                    saveOptions();
                });
            }
        }
        content.addArrangedSubview(categoryCard);

        content.addArrangedSubview(Views.header(strings.get("section_storage")));
        UIStackView storageCard = Views.card(8);
        directIoSwitch = new UISwitch();
        directIoSwitch.addOnValueChangedListener(control -> saveOptions());
        storageCard.addArrangedSubview(Views.switchRow(strings.get("storage_direct_io"), directIoSwitch));
        storageLabel = Views.caption("");
        storageCard.addArrangedSubview(storageLabel);
        content.addArrangedSubview(storageCard);

        content.addArrangedSubview(Views.caption(strings.get("keep_foreground")));
        startButton = Views.button(strings.get("start"), UIButtonConfiguration.filledButtonConfiguration(), this::startRun);
        cancelButton = Views.button(strings.get("cancel"), UIButtonConfiguration.grayButtonConfiguration(), session::cancel);
        UIStackView actions = Views.horizontal(12);
        actions.setAlignment(UIStackViewAlignment.Fill);
        actions.setDistribution(UIStackViewDistribution.FillEqually);
        actions.addArrangedSubview(startButton);
        actions.addArrangedSubview(cancelButton);
        content.addArrangedSubview(actions);

        progressCard = Views.card(8);
        progressTitle = Views.label("", UIFontTextStyle.Headline, UIColor.label());
        progressBar = new UIProgressView(UIProgressViewStyle.Default);
        progressDetail = Views.caption("");
        progressCard.addArrangedSubview(progressTitle);
        progressCard.addArrangedSubview(progressBar);
        progressCard.addArrangedSubview(progressDetail);
        content.addArrangedSubview(progressCard);

        resultsSection = Views.vertical(8);
        content.addArrangedSubview(resultsSection);
    }

    // ---------------------------------------------------------------- options

    private void restoreOptions() {
        BenchmarkMode mode = BenchmarkMode.Standard;
        String saved = settings.get("mode");
        for (BenchmarkMode candidate : MODES) {
            if (candidate.name().equals(saved)) {
                mode = candidate;
            }
        }
        modeControl.setSelectedSegment(indexOf(mode));
        for (BenchmarkCategory category : CATEGORIES) {
            if (category != BenchmarkCategory.Gpu) {
                categorySwitches.get(category).setOn(settings.getBoolean("category." + category.name(), true));
            }
        }
        directIoSwitch.setOn(settings.getBoolean("storage.directIo", true));
        renderModeHint();
    }

    private void saveOptions() {
        settings.put("mode", selectedMode().name());
        for (BenchmarkCategory category : CATEGORIES) {
            if (category != BenchmarkCategory.Gpu) {
                settings.put("category." + category.name(), Boolean.toString(categorySwitches.get(category).isOn()));
            }
        }
        settings.put("storage.directIo", Boolean.toString(directIoSwitch.isOn()));
        settings.save();
    }

    private BenchmarkMode selectedMode() {
        long index = modeControl.getSelectedSegment();
        return index >= 0 && index < MODES.length ? MODES[(int) index] : BenchmarkMode.Standard;
    }

    private static int indexOf(BenchmarkMode mode) {
        for (int i = 0; i < MODES.length; i++) {
            if (MODES[i] == mode) {
                return i;
            }
        }
        return 1;
    }

    private void startRun() {
        Set<BenchmarkCategory> categories = EnumSet.noneOf(BenchmarkCategory.class);
        for (BenchmarkCategory category : CATEGORIES) {
            if (category != BenchmarkCategory.Gpu && categorySwitches.get(category).isOn()) {
                categories.add(category);
            }
        }
        if (categories.isEmpty()) {
            showMessage(strings.get("select_category"));
            return;
        }
        saveOptions();
        BenchmarkRequest request = new BenchmarkRequest(categories, selectedMode(), GpuTestOptions.defaults(),
                new StorageTestOptions(null, null, directIoSwitch.isOn()), null, null, null);
        session.start(request);
    }

    // ---------------------------------------------------------------- rendering

    private void render() {
        renderInputs();
        renderDevice();
        renderProgress();
        renderResults();
        // A benchmark run must not be interrupted by the screen lock (iOS would suspend the app).
        UIApplication.getSharedApplication().setIdleTimerDisabled(session.isRunning());
    }

    private void renderInputs() {
        boolean idle = !session.isRunning();
        modeControl.setEnabled(idle);
        for (Map.Entry<BenchmarkCategory, UISwitch> entry : categorySwitches.entrySet()) {
            entry.getValue().setEnabled(idle && entry.getKey() != BenchmarkCategory.Gpu);
        }
        directIoSwitch.setEnabled(idle && categorySwitches.get(BenchmarkCategory.Storage).isOn());
        startButton.setEnabled(idle);
        reportsItem.setEnabled(idle);
        cancelButton.setEnabled(session.isRunning() && !session.isCancelling());
        Views.setTitle(cancelButton, session.isCancelling() ? strings.get("cancelling") : strings.get("cancel"));
        renderStorage();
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

    /** The folder the storage tests write in, with the free space of its volume (shown here, never exported). */
    private void renderStorage() {
        IosPlatform platform = IosServices.platform();
        StringBuilder text = new StringBuilder(strings.get("storage_folder")).append(": ").append(strings.get("storage_default"));
        File existing = new File(platform.storageRoot(), StorageSession.FOLDER_NAME);
        while (existing != null && !existing.isDirectory()) {
            existing = existing.getParentFile();
        }
        if (existing != null && existing.getTotalSpace() > 0) {
            String type = platform.storageIo().fileSystemType(existing);
            String free = texts.get("storage.free", "{0} free of {1} ({2})")
                    .replace("{0}", Format.bytes(existing.getUsableSpace(), locale))
                    .replace("{1}", Format.bytes(existing.getTotalSpace(), locale))
                    .replace("{2}", type != null ? type : "?");
            text.append("\n").append(free);
        }
        storageLabel.setText(text.toString());
    }

    private void renderDevice() {
        HardwareSnapshot device = session.device();
        if (device == null) {
            deviceLabel.setText(session.isDeviceReady() ? strings.get("device_unavailable") : strings.get("device_loading"));
            return;
        }
        List<String> lines = new ArrayList<>();
        lines.add(DeviceIdentity.defaultName(device));
        StringBuilder cpu = new StringBuilder();
        if (device.cpu.performanceCores != null && device.cpu.efficiencyCores != null) {
            cpu.append(device.cpu.performanceCores).append("P + ").append(device.cpu.efficiencyCores).append("E · ");
        }
        cpu.append(device.cpu.logicalProcessors).append(" threads");
        if (device.cpu.identification != null) {
            cpu.append(" · ").append(device.cpu.identification);
        }
        lines.add(cpu.toString());
        StringBuilder system = new StringBuilder();
        for (HardwareSnapshot.GpuInfo gpu : device.gpus) {
            if (gpu.name != null && !gpu.name.isEmpty()) {
                system.append(gpu.name).append(" · ");
            }
        }
        if (device.memory.totalBytes != null) {
            system.append(Format.bytes(device.memory.totalBytes, locale)).append(" RAM · ");
        }
        system.append(device.system.osDescription());
        lines.add(system.toString());
        lines.add(IosServices.platform().runtime().frameworkDescription);
        deviceLabel.setText(String.join("\n", lines));
    }

    private void renderProgress() {
        if (!session.isRunning()) {
            progressCard.setHidden(true);
            return;
        }
        progressCard.setHidden(false);
        BenchmarkProgress progress = session.progress();
        if (progress == null) {
            progressBar.setProgress(0f, false);
            progressTitle.setText(session.isCancelling() ? strings.get("cancelling") : strings.get("preparing"));
            progressDetail.setText(" ");
            return;
        }
        progressBar.setProgress((float) Math.max(0, Math.min(1, progress.overallFraction)), true);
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
        Views.clear(resultsSection);
        BenchmarkRun run = session.lastRun();
        String failure = session.failure();
        if (session.isRunning() || (run == null && failure == null)) {
            resultsSection.setHidden(true);
            return;
        }
        resultsSection.setHidden(false);
        resultsSection.addArrangedSubview(Views.header(strings.get("results")));
        if (failure != null) {
            resultsSection.addArrangedSubview(Views.label(strings.format("run_failed", failure), UIFontTextStyle.Body, Views.WARNING));
        }
        if (run != null) {
            renderRun(run);
        }
    }

    private void renderRun(BenchmarkRun run) {
        String when = DateFormat.getDateTimeInstance(DateFormat.SHORT, DateFormat.SHORT, locale).format(new Date(run.startedAtMillis));
        resultsSection.addArrangedSubview(Views.body(texts.status(run.status) + " · " + texts.mode(run.mode) + " · " + when + " · "
                + Format.duration(run.durationTicks() / 1e7)));
        if (run.statusMessage != null) {
            resultsSection.addArrangedSubview(Views.caption(texts.message(run.statusMessage)));
        }

        UIStackView scores = Views.card(6);
        int shown = 0;
        for (ScoreKind kind : SCORE_ORDER) {
            CategoryScore score = run.score(kind);
            if (score == null) {
                continue;
            }
            shown++;
            scores.addArrangedSubview(Views.valueRow(texts.score(kind), Format.number(score.value, 0, locale), UIFontTextStyle.Body,
                    kind == ScoreKind.Overall));
            if (score.isPartial) {
                scores.addArrangedSubview(Views.caption(texts.partial(score.componentsIncluded, score.componentsExpected)));
            }
        }
        if (shown > 0) {
            resultsSection.addArrangedSubview(scores);
            resultsSection.addArrangedSubview(Views.caption(strings.get("scores_comparable")));
        } else {
            resultsSection.addArrangedSubview(Views.body(strings.get("no_scores")));
        }

        if (!run.conditions.warnings.isEmpty()) {
            resultsSection.addArrangedSubview(Views.header(strings.get("warnings")));
            UIStackView warnings = Views.card(6);
            for (String warning : run.conditions.warnings) {
                warnings.addArrangedSubview(Views.body("• " + texts.message(warning)));
            }
            resultsSection.addArrangedSubview(warnings);
        }

        resultsSection.addArrangedSubview(Views.header(strings.get("tests")));
        UIStackView tests = Views.card(12);
        for (TestResult test : run.tests) {
            tests.addArrangedSubview(testRow(test));
        }
        resultsSection.addArrangedSubview(tests);

        String saveFailure = session.saveFailure();
        if (saveFailure != null) {
            resultsSection.addArrangedSubview(Views.label(strings.format("save_failed", saveFailure), UIFontTextStyle.Body, Views.WARNING));
        }
        File report = session.lastReport();
        if (report != null) {
            resultsSection.addArrangedSubview(Views.caption(strings.format("saved_as", report.getName())));
            UIButton[] share = new UIButton[1];
            share[0] = Views.button(strings.get("share"), UIButtonConfiguration.tintedButtonConfiguration(),
                    () -> Views.share(this, report, share[0]));
            resultsSection.addArrangedSubview(share[0]);
        }
    }

    private UIView testRow(TestResult test) {
        UIStackView row = Views.vertical(2);
        row.addArrangedSubview(Views.label(texts.testName(test.definition.id, test.definition.name), UIFontTextStyle.Headline, UIColor.label()));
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
        boolean failed = test.outcome == TestOutcome.Failed || test.validation == ValidationStatus.Failed;
        row.addArrangedSubview(Views.label(detail, UIFontTextStyle.Subheadline, failed ? Views.WARNING : UIColor.secondaryLabel()));
        for (String warning : test.warnings) {
            row.addArrangedSubview(Views.caption("• " + texts.message(warning)));
        }
        return row;
    }

    /** Brings the results of a finished run into view. */
    private void scrollToResults() {
        if (resultsSection.isHidden()) {
            return;
        }
        scroll.layoutIfNeeded();
        double top = content.getFrame().getMinY() + resultsSection.getFrame().getMinY();
        double visible = scroll.getBounds().getHeight() - scroll.getAdjustedContentInset().getTop() - scroll.getAdjustedContentInset().getBottom();
        scroll.scrollRectToVisible(new CGRect(0, top, 1, Math.max(1, visible)), true);
    }

    // ---------------------------------------------------------------- reports

    private void showSavedReports() {
        if (session.isRunning()) {
            return;
        }
        getNavigationController().pushViewController(new ReportsViewController(strings), true);
    }

    private void showMessage(String message) {
        UIAlertController alert = new UIAlertController(strings.get("app_name"), message, UIAlertControllerStyle.Alert);
        alert.addAction(new UIAlertAction(strings.get("close"), UIAlertActionStyle.Default, action -> { }));
        presentViewController(alert, true, null);
    }
}
