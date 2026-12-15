package io.github.hardwarebenchmark.java;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.ActivityNotFoundException;
import android.content.ClipData;
import android.content.Intent;
import android.content.SharedPreferences;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.text.TextUtils;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.view.WindowInsets;
import android.view.WindowManager;
import android.widget.ArrayAdapter;
import android.widget.Button;
import android.widget.CheckBox;
import android.widget.LinearLayout;
import android.widget.ProgressBar;
import android.widget.RadioButton;
import android.widget.RadioGroup;
import android.widget.ScrollView;
import android.widget.Spinner;
import android.widget.TextView;
import android.widget.Toast;

import io.github.hardwarebenchmark.java.core.BenchmarkCategory;
import io.github.hardwarebenchmark.java.core.BenchmarkMode;
import io.github.hardwarebenchmark.java.core.ScoreKind;
import io.github.hardwarebenchmark.java.core.TestOutcome;
import io.github.hardwarebenchmark.java.core.TestResult;
import io.github.hardwarebenchmark.java.core.ValidationStatus;
import io.github.hardwarebenchmark.java.device.DeviceIdentity;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot;
import io.github.hardwarebenchmark.java.export.ReportFiles;
import io.github.hardwarebenchmark.java.export.ReportProvider;
import io.github.hardwarebenchmark.java.gpu.GpuQualityPreset;
import io.github.hardwarebenchmark.java.gpu.GpuResolution;
import io.github.hardwarebenchmark.java.gpu.GpuTestOptions;
import io.github.hardwarebenchmark.java.run.BenchmarkProgress;
import io.github.hardwarebenchmark.java.run.BenchmarkRequest;
import io.github.hardwarebenchmark.java.run.BenchmarkRun;
import io.github.hardwarebenchmark.java.run.CategoryScore;
import io.github.hardwarebenchmark.java.run.RunSession;
import io.github.hardwarebenchmark.java.ui.AppServices;
import io.github.hardwarebenchmark.java.ui.Format;
import io.github.hardwarebenchmark.java.ui.Texts;

import java.io.File;
import java.io.IOException;
import java.io.OutputStream;
import java.text.DateFormat;
import java.util.ArrayList;
import java.util.Date;
import java.util.EnumMap;
import java.util.EnumSet;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.Set;

/**
 * The only screen: run options, progress, and the result of the last run with its saved report (save as, share).
 * The run itself lives in the process-wide {@link RunSession} ({@link AppServices#session()}), so it survives this activity.
 */
public final class MainActivity extends Activity implements RunSession.Listener {
    private static final int REQUEST_EXPORT = 1;
    private static final String STATE_PENDING_EXPORT = "pendingExport";
    private static final String PREFERENCES = "settings";
    private static final int WARNING_COLOR = 0xFFD06000;
    private static final ScoreKind[] SCORE_ORDER = {
        ScoreKind.Overall, ScoreKind.Cpu, ScoreKind.CpuSingleCore, ScoreKind.CpuMultiCore,
        ScoreKind.Gpu, ScoreKind.GpuCompute, ScoreKind.Memory, ScoreKind.Storage,
    };
    private static final BenchmarkMode[] MODES = {BenchmarkMode.Quick, BenchmarkMode.Standard, BenchmarkMode.Extended};

    private final Handler main = new Handler(Looper.getMainLooper());
    private RunSession session;
    private Texts texts;
    private Locale locale;

    private ScrollView scroll;
    private TextView deviceText;
    private final Map<BenchmarkMode, RadioButton> modeButtons = new EnumMap<>(BenchmarkMode.class);
    private TextView modeHint;
    private final Map<BenchmarkCategory, CheckBox> categoryBoxes = new EnumMap<>(BenchmarkCategory.class);
    private Spinner presetSpinner;
    private Spinner resolutionSpinner;
    private Button startButton;
    private Button cancelButton;
    private Button savedReportsButton;
    private LinearLayout progressSection;
    private ProgressBar progressBar;
    private TextView progressTitle;
    private TextView progressDetail;
    private LinearLayout resultsSection;

    /** Saved report waiting for the document picker (Save as…). */
    private String pendingExport;

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        AppServices.initialize(this);
        session = AppServices.session();
        locale = getResources().getConfiguration().getLocales().get(0);
        try {
            texts = AppServices.texts(this, locale);
        } catch (IOException ex) {
            throw new IllegalStateException("The localization assets are missing.", ex);
        }
        if (savedInstanceState != null) {
            pendingExport = savedInstanceState.getString(STATE_PENDING_EXPORT);
        }
        setContentView(buildContent());
        restoreOptions();
        session.loadDevice();
    }

    @Override
    protected void onStart() {
        super.onStart();
        session.attach(this);
        render();
    }

    @Override
    protected void onStop() {
        session.detach(this);
        super.onStop();
    }

    @Override
    protected void onSaveInstanceState(Bundle outState) {
        super.onSaveInstanceState(outState);
        outState.putString(STATE_PENDING_EXPORT, pendingExport);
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
                if (resultsSection.getVisibility() == View.VISIBLE) {
                    scroll.post(() -> scroll.smoothScrollTo(0, resultsSection.getTop()));
                }
                break;
            default:
                render();
                break;
        }
    }

    // ---------------------------------------------------------------- layout

    private View buildContent() {
        scroll = new ScrollView(this);
        scroll.setFillViewport(true);
        LinearLayout root = vertical();
        int padding = dp(16);
        root.setPadding(padding, padding, padding, padding);
        scroll.addView(root, new ScrollView.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));
        applySystemBarInsets(scroll, root, padding);

        root.addView(text(getString(R.string.app_name), android.R.style.TextAppearance_Material_Headline));
        TextView subtitle = text(getString(R.string.subtitle), android.R.style.TextAppearance_Material_Caption);
        root.addView(subtitle, margins(0, dp(4), 0, 0));
        deviceText = text(getString(R.string.device_loading), android.R.style.TextAppearance_Material_Body1);
        root.addView(deviceText, margins(0, dp(12), 0, 0));
        if (!AppServices.platform(this).runtime().isOptimizedBuild) {
            TextView warning = text(getString(R.string.debug_build_warning), android.R.style.TextAppearance_Material_Body1);
            warning.setTextColor(WARNING_COLOR);
            root.addView(warning, margins(0, dp(8), 0, 0));
        }

        root.addView(header(getString(R.string.section_mode)), margins(0, dp(20), 0, 0));
        RadioGroup modeGroup = new RadioGroup(this);
        modeGroup.setOrientation(RadioGroup.HORIZONTAL);
        for (BenchmarkMode mode : MODES) {
            RadioButton button = new RadioButton(this);
            button.setId(View.generateViewId());
            button.setText(texts.mode(mode));
            modeGroup.addView(button, new RadioGroup.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1));
            modeButtons.put(mode, button);
        }
        modeGroup.setOnCheckedChangeListener((group, id) -> renderModeHint());
        root.addView(modeGroup);
        modeHint = text("", android.R.style.TextAppearance_Material_Caption);
        root.addView(modeHint);

        root.addView(header(getString(R.string.section_categories)), margins(0, dp(20), 0, 0));
        LinearLayout categories = vertical();
        for (BenchmarkCategory category : BenchmarkCategory.values()) {
            CheckBox box = new CheckBox(this);
            box.setText(texts.category(category));
            categories.addView(box);
            categoryBoxes.put(category, box);
        }
        root.addView(categories);
        categoryBoxes.get(BenchmarkCategory.Gpu).setOnCheckedChangeListener((button, checked) -> renderInputs());

        root.addView(header(getString(R.string.section_gpu)), margins(0, dp(20), 0, 0));
        List<String> presets = new ArrayList<>();
        for (GpuQualityPreset preset : GpuQualityPreset.values()) {
            presets.add(texts.preset(preset));
        }
        presetSpinner = spinner(presets);
        root.addView(labeled(getString(R.string.gpu_preset), presetSpinner));
        List<String> resolutions = new ArrayList<>();
        for (GpuResolution resolution : GpuResolution.values()) {
            resolutions.add(resolution.label + " (" + resolution.width + "×" + resolution.height + ")");
        }
        resolutionSpinner = spinner(resolutions);
        root.addView(labeled(getString(R.string.gpu_resolution), resolutionSpinner));

        LinearLayout buttons = new LinearLayout(this);
        buttons.setOrientation(LinearLayout.HORIZONTAL);
        startButton = new Button(this);
        startButton.setText(R.string.start);
        startButton.setOnClickListener(v -> startRun());
        cancelButton = new Button(this);
        cancelButton.setText(R.string.cancel);
        cancelButton.setOnClickListener(v -> session.cancel());
        buttons.addView(startButton, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1));
        buttons.addView(cancelButton, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1));
        root.addView(buttons, margins(0, dp(20), 0, 0));
        savedReportsButton = new Button(this);
        savedReportsButton.setText(R.string.saved_reports);
        savedReportsButton.setOnClickListener(v -> showSavedReports());
        root.addView(savedReportsButton);

        progressSection = vertical();
        progressBar = new ProgressBar(this, null, android.R.attr.progressBarStyleHorizontal);
        progressBar.setMax(1000);
        progressSection.addView(progressBar, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));
        progressTitle = text("", android.R.style.TextAppearance_Material_Subhead);
        progressSection.addView(progressTitle, margins(0, dp(8), 0, 0));
        progressDetail = text("", android.R.style.TextAppearance_Material_Body1);
        progressSection.addView(progressDetail);
        TextView keep = text(getString(R.string.keep_foreground), android.R.style.TextAppearance_Material_Caption);
        progressSection.addView(keep, margins(0, dp(8), 0, 0));
        root.addView(progressSection, margins(0, dp(16), 0, 0));

        resultsSection = vertical();
        root.addView(resultsSection, margins(0, dp(8), 0, 0));
        return scroll;
    }

    /** From Android 15 the window is drawn behind the system bars: keep the content clear of them. */
    @SuppressWarnings("deprecation")
    private static void applySystemBarInsets(View target, View padded, int padding) {
        target.setOnApplyWindowInsetsListener((view, insets) -> {
            int left;
            int top;
            int right;
            int bottom;
            if (Build.VERSION.SDK_INT >= 30) {
                android.graphics.Insets bars = insets.getInsets(WindowInsets.Type.systemBars() | WindowInsets.Type.displayCutout());
                left = bars.left;
                top = bars.top;
                right = bars.right;
                bottom = bars.bottom;
            } else {
                left = insets.getSystemWindowInsetLeft();
                top = insets.getSystemWindowInsetTop();
                right = insets.getSystemWindowInsetRight();
                bottom = insets.getSystemWindowInsetBottom();
            }
            padded.setPadding(padding + left, padding + top, padding + right, padding + bottom);
            return insets;
        });
    }

    // ---------------------------------------------------------------- options

    private void restoreOptions() {
        SharedPreferences preferences = getSharedPreferences(PREFERENCES, MODE_PRIVATE);
        BenchmarkMode mode = parse(BenchmarkMode.class, preferences.getString("mode", null), BenchmarkMode.Standard);
        modeButtons.get(mode).setChecked(true);
        for (Map.Entry<BenchmarkCategory, CheckBox> entry : categoryBoxes.entrySet()) {
            entry.getValue().setChecked(preferences.getBoolean("category." + entry.getKey().name(), true));
        }
        GpuTestOptions defaults = GpuTestOptions.defaults();
        presetSpinner.setSelection(parse(GpuQualityPreset.class, preferences.getString("gpu.preset", null), defaults.preset).ordinal());
        resolutionSpinner.setSelection(parse(GpuResolution.class, preferences.getString("gpu.resolution", null), defaults.resolution).ordinal());
        renderModeHint();
    }

    private void saveOptions(BenchmarkMode mode, Set<BenchmarkCategory> categories, GpuQualityPreset preset, GpuResolution resolution) {
        SharedPreferences.Editor editor = getSharedPreferences(PREFERENCES, MODE_PRIVATE).edit();
        editor.putString("mode", mode.name());
        for (BenchmarkCategory category : BenchmarkCategory.values()) {
            editor.putBoolean("category." + category.name(), categories.contains(category));
        }
        editor.putString("gpu.preset", preset.name());
        editor.putString("gpu.resolution", resolution.name());
        editor.apply();
    }

    private static <T extends Enum<T>> T parse(Class<T> type, String name, T fallback) {
        if (name != null) {
            try {
                return Enum.valueOf(type, name);
            } catch (IllegalArgumentException ignored) {
                // an option of an older version
            }
        }
        return fallback;
    }

    private BenchmarkMode selectedMode() {
        for (Map.Entry<BenchmarkMode, RadioButton> entry : modeButtons.entrySet()) {
            if (entry.getValue().isChecked()) {
                return entry.getKey();
            }
        }
        return BenchmarkMode.Standard;
    }

    private void startRun() {
        Set<BenchmarkCategory> categories = new LinkedHashSet<>();
        for (Map.Entry<BenchmarkCategory, CheckBox> entry : categoryBoxes.entrySet()) {
            if (entry.getValue().isChecked()) {
                categories.add(entry.getKey());
            }
        }
        if (categories.isEmpty()) {
            Toast.makeText(this, R.string.select_category, Toast.LENGTH_LONG).show();
            return;
        }
        BenchmarkMode mode = selectedMode();
        GpuQualityPreset preset = GpuQualityPreset.values()[presetSpinner.getSelectedItemPosition()];
        GpuResolution resolution = GpuResolution.values()[resolutionSpinner.getSelectedItemPosition()];
        saveOptions(mode, categories, preset, resolution);
        BenchmarkRequest request = new BenchmarkRequest(EnumSet.copyOf(categories), mode, new GpuTestOptions(preset, resolution, false),
                true, null, null, null);
        session.start(request);
    }

    // ---------------------------------------------------------------- rendering

    private void render() {
        renderInputs();
        renderDevice();
        renderProgress();
        renderResults();
        if (session.isRunning()) {
            getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        } else {
            getWindow().clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        }
    }

    private void renderInputs() {
        boolean idle = !session.isRunning();
        for (RadioButton button : modeButtons.values()) {
            button.setEnabled(idle);
        }
        for (CheckBox box : categoryBoxes.values()) {
            box.setEnabled(idle);
        }
        boolean gpu = categoryBoxes.get(BenchmarkCategory.Gpu).isChecked();
        presetSpinner.setEnabled(idle && gpu);
        resolutionSpinner.setEnabled(idle && gpu);
        startButton.setEnabled(idle);
        savedReportsButton.setEnabled(idle);
        cancelButton.setEnabled(session.isRunning() && !session.isCancelling());
        cancelButton.setText(session.isCancelling() ? R.string.cancelling : R.string.cancel);
    }

    private void renderModeHint() {
        switch (selectedMode()) {
            case Quick:
                modeHint.setText(R.string.mode_hint_quick);
                break;
            case Extended:
                modeHint.setText(R.string.mode_hint_extended);
                break;
            default:
                modeHint.setText(R.string.mode_hint_standard);
                break;
        }
    }

    private void renderDevice() {
        HardwareSnapshot device = session.device();
        if (device == null) {
            deviceText.setText(session.isDeviceReady() ? R.string.device_unavailable : R.string.device_loading);
            return;
        }
        List<String> lines = new ArrayList<>();
        lines.add(DeviceIdentity.defaultName(device));
        StringBuilder cpu = new StringBuilder();
        if (!TextUtils.isEmpty(device.cpu.model)) {
            cpu.append(device.cpu.model).append(" · ");
        }
        cpu.append(device.cpu.logicalProcessors).append(" threads");
        if (device.cpu.maxFrequencyMHz != null) {
            cpu.append(" · ").append(Format.number(device.cpu.maxFrequencyMHz / 1000, 2, locale)).append(" GHz");
        }
        lines.add(cpu.toString());
        List<String> gpus = new ArrayList<>();
        for (HardwareSnapshot.GpuInfo gpu : device.gpus) {
            if (!TextUtils.isEmpty(gpu.name)) {
                gpus.add(gpu.name);
            }
        }
        StringBuilder system = new StringBuilder();
        if (!gpus.isEmpty()) {
            system.append(TextUtils.join(", ", gpus)).append(" · ");
        }
        if (device.memory.totalBytes != null) {
            system.append(Format.bytes(device.memory.totalBytes, locale)).append(" RAM · ");
        }
        system.append(device.system.osName != null ? device.system.osName : "Android");
        if (device.system.osVersion != null) {
            system.append(' ').append(device.system.osVersion);
        }
        lines.add(system.toString());
        lines.add(AppServices.platform(this).runtime().frameworkDescription);
        deviceText.setText(TextUtils.join("\n", lines));
    }

    private void renderProgress() {
        if (!session.isRunning()) {
            progressSection.setVisibility(View.GONE);
            return;
        }
        progressSection.setVisibility(View.VISIBLE);
        BenchmarkProgress progress = session.progress();
        if (progress == null) {
            progressBar.setIndeterminate(true);
            progressTitle.setText(session.isCancelling() ? R.string.cancelling : R.string.preparing);
            progressDetail.setText("");
            return;
        }
        progressBar.setIndeterminate(false);
        progressBar.setProgress((int) Math.round(Math.max(0, Math.min(1, progress.overallFraction)) * 1000));
        String title;
        if (session.isCancelling()) {
            title = getString(R.string.cancelling);
        } else if (progress.phase == BenchmarkProgress.Phase.Running && progress.currentTestId != null) {
            title = getString(R.string.progress_test, progress.testIndex, progress.testCount,
                    texts.testName(progress.currentTestId, progress.currentTestName));
        } else if (progress.phase == BenchmarkProgress.Phase.Preparing) {
            title = getString(R.string.preparing);
        } else {
            title = getString(R.string.finishing);
        }
        progressTitle.setText(title);
        progressDetail.setText(progress.remainingSeconds != null
                ? getString(R.string.progress_time, Format.duration(progress.elapsedSeconds), Format.duration(progress.remainingSeconds))
                : getString(R.string.progress_elapsed, Format.duration(progress.elapsedSeconds)));
    }

    private void renderResults() {
        resultsSection.removeAllViews();
        BenchmarkRun run = session.lastRun();
        String failure = session.failure();
        if (session.isRunning() || (run == null && failure == null)) {
            resultsSection.setVisibility(View.GONE);
            return;
        }
        resultsSection.setVisibility(View.VISIBLE);
        resultsSection.addView(header(getString(R.string.results)), margins(0, dp(20), 0, 0));
        if (failure != null) {
            TextView error = text(getString(R.string.run_failed, failure), android.R.style.TextAppearance_Material_Body1);
            error.setTextColor(WARNING_COLOR);
            resultsSection.addView(error);
        }
        if (run == null) {
            return;
        }
        String when = DateFormat.getDateTimeInstance(DateFormat.SHORT, DateFormat.SHORT, locale).format(new Date(run.startedAtMillis));
        resultsSection.addView(text(texts.status(run.status) + " · " + texts.mode(run.mode) + " · " + when + " · "
                + Format.duration(run.durationTicks() / 1e7), android.R.style.TextAppearance_Material_Body1));
        if (run.statusMessage != null) {
            resultsSection.addView(text(texts.message(run.statusMessage), android.R.style.TextAppearance_Material_Caption));
        }

        LinearLayout scores = vertical();
        GradientDrawable frame = new GradientDrawable();
        frame.setCornerRadius(dp(8));
        frame.setStroke(dp(1), 0x55888888);
        scores.setBackground(frame);
        scores.setPadding(dp(12), dp(8), dp(12), dp(8));
        int shown = 0;
        for (ScoreKind kind : SCORE_ORDER) {
            CategoryScore score = run.score(kind);
            if (score == null) {
                continue;
            }
            shown++;
            boolean overall = kind == ScoreKind.Overall;
            LinearLayout row = new LinearLayout(this);
            row.setOrientation(LinearLayout.HORIZONTAL);
            row.setGravity(Gravity.CENTER_VERTICAL);
            int appearance = overall ? android.R.style.TextAppearance_Material_Title : android.R.style.TextAppearance_Material_Subhead;
            TextView label = text(texts.score(kind), appearance);
            row.addView(label, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1));
            TextView value = text(Format.number(score.value, 0, locale), overall ? android.R.style.TextAppearance_Material_Headline : appearance);
            value.setTypeface(Typeface.DEFAULT_BOLD);
            row.addView(value);
            scores.addView(row, margins(0, dp(4), 0, 0));
            if (score.isPartial) {
                scores.addView(text(texts.partial(score.componentsIncluded, score.componentsExpected),
                        android.R.style.TextAppearance_Material_Caption));
            }
        }
        if (shown > 0) {
            resultsSection.addView(scores, margins(0, dp(8), 0, 0));
            resultsSection.addView(text(getString(R.string.scores_comparable), android.R.style.TextAppearance_Material_Caption),
                    margins(0, dp(4), 0, 0));
        } else {
            resultsSection.addView(text(getString(R.string.no_scores), android.R.style.TextAppearance_Material_Body1), margins(0, dp(8), 0, 0));
        }

        if (!run.conditions.warnings.isEmpty()) {
            resultsSection.addView(header(getString(R.string.warnings)), margins(0, dp(16), 0, 0));
            for (String warning : run.conditions.warnings) {
                resultsSection.addView(text("• " + texts.message(warning), android.R.style.TextAppearance_Material_Body1), margins(0, dp(2), 0, 0));
            }
        }

        resultsSection.addView(header(getString(R.string.tests)), margins(0, dp(16), 0, 0));
        for (TestResult test : run.tests) {
            resultsSection.addView(testRow(test), margins(0, dp(6), 0, 0));
        }

        File report = session.lastReport();
        String saveFailure = session.saveFailure();
        if (saveFailure != null) {
            TextView error = text(getString(R.string.save_failed, saveFailure), android.R.style.TextAppearance_Material_Body1);
            error.setTextColor(WARNING_COLOR);
            resultsSection.addView(error, margins(0, dp(16), 0, 0));
        }
        if (report != null) {
            resultsSection.addView(text(getString(R.string.saved_as, report.getName()), android.R.style.TextAppearance_Material_Caption),
                    margins(0, dp(16), 0, 0));
            LinearLayout actions = new LinearLayout(this);
            actions.setOrientation(LinearLayout.HORIZONTAL);
            Button export = new Button(this);
            export.setText(R.string.export);
            export.setOnClickListener(v -> export(report));
            Button share = new Button(this);
            share.setText(R.string.share);
            share.setOnClickListener(v -> share(report));
            actions.addView(export, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1));
            actions.addView(share, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1));
            resultsSection.addView(actions);
        }
    }

    private View testRow(TestResult test) {
        LinearLayout row = vertical();
        row.addView(text(texts.testName(test.definition.id, test.definition.name), android.R.style.TextAppearance_Material_Body2));
        String detail;
        if (test.outcome == TestOutcome.Completed) {
            StringBuilder builder = new StringBuilder();
            builder.append(Format.measurement(test.value(), locale)).append(' ').append(test.definition.unit);
            if (test.score != null) {
                builder.append(" · ").append(getString(R.string.test_score, Format.number(test.score, 0, locale)));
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
        TextView detailView = text(detail, android.R.style.TextAppearance_Material_Body1);
        if (test.outcome == TestOutcome.Failed || test.validation == ValidationStatus.Failed) {
            detailView.setTextColor(WARNING_COLOR);
        }
        row.addView(detailView);
        for (String warning : test.warnings) {
            row.addView(text("• " + texts.message(warning), android.R.style.TextAppearance_Material_Caption));
        }
        return row;
    }

    // ---------------------------------------------------------------- reports

    private void showSavedReports() {
        List<File> files = ReportFiles.list(this);
        if (files.isEmpty()) {
            Toast.makeText(this, R.string.no_saved_reports, Toast.LENGTH_LONG).show();
            return;
        }
        String[] names = new String[files.size()];
        for (int i = 0; i < names.length; i++) {
            names[i] = files.get(i).getName();
        }
        new AlertDialog.Builder(this)
                .setTitle(R.string.saved_reports)
                .setItems(names, (dialog, which) -> {
                    File file = files.get(which);
                    new AlertDialog.Builder(this)
                            .setTitle(file.getName())
                            .setPositiveButton(R.string.share, (d, w) -> share(file))
                            .setNeutralButton(R.string.export, (d, w) -> export(file))
                            .setNegativeButton(android.R.string.cancel, null)
                            .show();
                })
                .setNegativeButton(android.R.string.cancel, null)
                .show();
    }

    private void share(File report) {
        Uri uri = ReportProvider.uriFor(this, report);
        Intent send = new Intent(Intent.ACTION_SEND)
                .setType(ReportProvider.MIME_TYPE)
                .putExtra(Intent.EXTRA_STREAM, uri)
                .putExtra(Intent.EXTRA_SUBJECT, report.getName())
                .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
        send.setClipData(ClipData.newRawUri(report.getName(), uri));
        try {
            startActivity(Intent.createChooser(send, getString(R.string.share_title)));
        } catch (ActivityNotFoundException ex) {
            Toast.makeText(this, R.string.no_app, Toast.LENGTH_LONG).show();
        }
    }

    /** Save as…: the user picks the destination (Downloads, Drive…) in the system document picker. */
    private void export(File report) {
        Intent intent = new Intent(Intent.ACTION_CREATE_DOCUMENT)
                .addCategory(Intent.CATEGORY_OPENABLE)
                .setType(ReportProvider.MIME_TYPE)
                .putExtra(Intent.EXTRA_TITLE, report.getName());
        try {
            pendingExport = report.getName();
            startActivityForResult(intent, REQUEST_EXPORT);
        } catch (ActivityNotFoundException ex) {
            pendingExport = null;
            Toast.makeText(this, R.string.no_app, Toast.LENGTH_LONG).show();
        }
    }

    @Override
    protected void onActivityResult(int requestCode, int resultCode, Intent data) {
        super.onActivityResult(requestCode, resultCode, data);
        if (requestCode != REQUEST_EXPORT) {
            return;
        }
        File source = pendingExport != null ? ReportFiles.find(this, pendingExport) : null;
        pendingExport = null;
        Uri target = data != null ? data.getData() : null;
        if (resultCode != RESULT_OK || source == null || target == null) {
            return;
        }
        android.content.ContentResolver resolver = getContentResolver();
        new Thread(() -> {
            String error = null;
            try (OutputStream out = resolver.openOutputStream(target)) {
                if (out == null) {
                    throw new IOException("The destination cannot be written.");
                }
                ReportFiles.copy(source, out);
            } catch (IOException | RuntimeException ex) {
                error = ex.getMessage() != null ? ex.getMessage() : ex.getClass().getSimpleName();
            }
            String message = error == null ? getString(R.string.export_done) : getString(R.string.save_failed, error);
            main.post(() -> Toast.makeText(getApplicationContext(), message, Toast.LENGTH_LONG).show());
        }, "hb-export").start();
    }

    // ---------------------------------------------------------------- widgets

    private int dp(int value) {
        return Math.round(value * getResources().getDisplayMetrics().density);
    }

    private LinearLayout vertical() {
        LinearLayout layout = new LinearLayout(this);
        layout.setOrientation(LinearLayout.VERTICAL);
        return layout;
    }

    private TextView text(CharSequence value, int appearance) {
        TextView view = new TextView(this);
        view.setTextAppearance(appearance);
        view.setText(value);
        return view;
    }

    private TextView header(String value) {
        TextView view = text(value, android.R.style.TextAppearance_Material_Title);
        view.setTextColor(getColor(R.color.accent));
        return view;
    }

    private LinearLayout labeled(String label, View field) {
        LinearLayout row = new LinearLayout(this);
        row.setOrientation(LinearLayout.HORIZONTAL);
        row.setGravity(Gravity.CENTER_VERTICAL);
        row.addView(text(label, android.R.style.TextAppearance_Material_Body1), new LinearLayout.LayoutParams(dp(110), ViewGroup.LayoutParams.WRAP_CONTENT));
        row.addView(field, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1));
        return row;
    }

    private Spinner spinner(List<String> items) {
        Spinner spinner = new Spinner(this);
        ArrayAdapter<String> adapter = new ArrayAdapter<>(this, android.R.layout.simple_spinner_item, items);
        adapter.setDropDownViewResource(android.R.layout.simple_spinner_dropdown_item);
        spinner.setAdapter(adapter);
        return spinner;
    }

    private static LinearLayout.LayoutParams margins(int left, int top, int right, int bottom) {
        LinearLayout.LayoutParams params = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        params.setMargins(left, top, right, bottom);
        return params;
    }
}
