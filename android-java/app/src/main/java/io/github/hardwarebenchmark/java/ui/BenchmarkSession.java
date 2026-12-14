package io.github.hardwarebenchmark.java.ui;

import android.content.Context;
import android.os.Handler;
import android.os.Looper;
import android.util.Log;

import io.github.hardwarebenchmark.java.core.CancellationToken;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot;
import io.github.hardwarebenchmark.java.export.ReportFiles;
import io.github.hardwarebenchmark.java.run.BenchmarkOrchestrator;
import io.github.hardwarebenchmark.java.run.BenchmarkProgress;
import io.github.hardwarebenchmark.java.run.BenchmarkRequest;
import io.github.hardwarebenchmark.java.run.BenchmarkRun;

import java.io.File;

/**
 * The run in progress and the last result, kept for the whole process so that a recreated activity finds them.
 * The run executes on its own thread; every state change is published on the main thread, where all methods of
 * this class must be called.
 */
public final class BenchmarkSession {
    private static final String TAG = "HardwareBenchmark";
    private static final BenchmarkSession INSTANCE = new BenchmarkSession();

    public enum Event { STATE, PROGRESS, FINISHED, DEVICE }

    public interface Listener {
        void onSessionEvent(Event event);
    }

    private Listener listener;

    private boolean running;
    private boolean cancelling;
    private CancellationToken token;
    private BenchmarkProgress progress;
    private BenchmarkRun lastRun;
    private File lastReport;
    private String failure;
    private String saveFailure;

    private HardwareSnapshot device;
    private boolean deviceRequested;
    private boolean deviceReady;

    private BenchmarkSession() {
    }

    public static BenchmarkSession get() {
        return INSTANCE;
    }

    public void attach(Listener value) {
        listener = value;
    }

    public void detach(Listener value) {
        if (listener == value) {
            listener = null;
        }
    }

    public boolean isRunning() {
        return running;
    }

    public boolean isCancelling() {
        return cancelling;
    }

    /** Progress of the current run (null before the first report). */
    public BenchmarkProgress progress() {
        return progress;
    }

    public BenchmarkRun lastRun() {
        return lastRun;
    }

    /** Saved report of the last run, or null. */
    public File lastReport() {
        return lastReport;
    }

    /** Why the last run could not run at all, or null. */
    public String failure() {
        return failure;
    }

    /** Why the report of the last run could not be saved, or null. */
    public String saveFailure() {
        return saveFailure;
    }

    /** Hardware read at start-up for the summary on screen (null until read, or if it could not be read). */
    public HardwareSnapshot device() {
        return device;
    }

    /** True once the start-up hardware reading has finished, successfully or not. */
    public boolean isDeviceReady() {
        return deviceReady;
    }

    public void loadDevice(Context context) {
        if (deviceRequested) {
            return;
        }
        deviceRequested = true;
        Context app = context.getApplicationContext();
        new Thread(() -> {
            HardwareSnapshot snapshot = null;
            try {
                snapshot = AppServices.platform(app).captureHardware();
            } catch (RuntimeException ex) {
                Log.w(TAG, "Could not read the hardware information.", ex);
            }
            HardwareSnapshot result = snapshot;
            postToMain(() -> {
                device = result;
                deviceReady = true;
                dispatch(Event.DEVICE);
            });
        }, "hb-device").start();
    }

    /** Starts a run unless one is in progress. */
    public boolean start(Context context, BenchmarkRequest request) {
        if (running) {
            return false;
        }
        Context app = context.getApplicationContext();
        CancellationToken current = new CancellationToken();
        token = current;
        running = true;
        cancelling = false;
        progress = null;
        failure = null;
        saveFailure = null;
        // The previous result stays available in its saved report.
        lastRun = null;
        lastReport = null;
        Thread worker = new Thread(() -> execute(app, request, current), "hb-benchmark");
        worker.start();
        dispatch(Event.STATE);
        return true;
    }

    public void cancel() {
        if (running && !cancelling) {
            cancelling = true;
            token.cancel();
            dispatch(Event.STATE);
        }
    }

    private void execute(Context app, BenchmarkRequest request, CancellationToken current) {
        BenchmarkRun run = null;
        File report = null;
        String runError = null;
        String saveError = null;
        try {
            BenchmarkOrchestrator orchestrator = new BenchmarkOrchestrator(AppServices.platform(app), AppServices.scoring(app),
                    message -> Log.i(TAG, message));
            run = orchestrator.run(request, value -> postToMain(() -> onProgress(current, value)), current);
            try {
                report = ReportFiles.save(app, run, AppServices.generator(app));
            } catch (Exception ex) {
                Log.e(TAG, "Could not save the report.", ex);
                saveError = describe(ex);
            }
        } catch (Throwable ex) {
            Log.e(TAG, "The run failed.", ex);
            runError = describe(ex);
        }
        BenchmarkRun finishedRun = run;
        File finishedReport = report;
        String finishedError = runError;
        String finishedSaveError = saveError;
        postToMain(() -> {
            if (token != current) {
                return;
            }
            running = false;
            cancelling = false;
            progress = null;
            failure = finishedError;
            saveFailure = finishedSaveError;
            lastRun = finishedRun;
            lastReport = finishedReport;
            dispatch(Event.FINISHED);
        });
    }

    private void onProgress(CancellationToken current, BenchmarkProgress value) {
        if (token == current && running) {
            progress = value;
            dispatch(Event.PROGRESS);
        }
    }

    private static void postToMain(Runnable action) {
        new Handler(Looper.getMainLooper()).post(action);
    }

    private void dispatch(Event event) {
        if (listener != null) {
            listener.onSessionEvent(event);
        }
    }

    private static String describe(Throwable ex) {
        String message = ex.getMessage();
        return message != null && !message.trim().isEmpty() ? message : ex.getClass().getSimpleName();
    }
}
