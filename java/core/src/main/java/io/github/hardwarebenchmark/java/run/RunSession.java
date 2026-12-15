package io.github.hardwarebenchmark.java.run;

import io.github.hardwarebenchmark.java.core.CancellationToken;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot;
import io.github.hardwarebenchmark.java.scoring.ScoringModel;

import java.io.File;
import java.io.IOException;
import java.util.concurrent.Executor;

/**
 * The run in progress and the last result of an app with a screen (Android, desktop, iOS). The run executes on its
 * own thread; every state change is published through the UI executor, on whose thread all methods of this class
 * must be called.
 */
public final class RunSession {
    public enum Event { STATE, PROGRESS, FINISHED, DEVICE }

    public interface Listener {
        void onSessionEvent(Event event);
    }

    /** What the session needs from the app; called on the session's worker threads. */
    public interface Host {
        BenchmarkPlatform platform();

        ScoringModel scoring() throws IOException;

        /** Saves the report of a finished run and returns its file. */
        File save(BenchmarkRun run) throws IOException;

        void log(String message);

        void logError(String message, Throwable error);
    }

    private final Host host;
    private final Executor ui;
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

    public RunSession(Host host, Executor ui) {
        this.host = host;
        this.ui = ui;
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

    public void loadDevice() {
        if (deviceRequested) {
            return;
        }
        deviceRequested = true;
        Thread reader = new Thread(() -> {
            HardwareSnapshot snapshot = null;
            try {
                snapshot = host.platform().captureHardware();
            } catch (RuntimeException ex) {
                host.logError("Could not read the hardware information.", ex);
            }
            HardwareSnapshot result = snapshot;
            ui.execute(() -> {
                device = result;
                deviceReady = true;
                dispatch(Event.DEVICE);
            });
        }, "hb-device");
        reader.setDaemon(true);
        reader.start();
    }

    /** Starts a run unless one is in progress. */
    public boolean start(BenchmarkRequest request) {
        if (running) {
            return false;
        }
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
        Thread worker = new Thread(() -> execute(request, current), "hb-benchmark");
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

    private void execute(BenchmarkRequest request, CancellationToken current) {
        BenchmarkRun run = null;
        File report = null;
        String runError = null;
        String saveError = null;
        try {
            BenchmarkOrchestrator orchestrator = new BenchmarkOrchestrator(host.platform(), host.scoring(), host::log);
            run = orchestrator.run(request, value -> ui.execute(() -> onProgress(current, value)), current);
            try {
                report = host.save(run);
            } catch (Exception ex) {
                host.logError("Could not save the report.", ex);
                saveError = describe(ex);
            }
        } catch (Throwable ex) {
            host.logError("The run failed.", ex);
            runError = describe(ex);
        }
        BenchmarkRun finishedRun = run;
        File finishedReport = report;
        String finishedError = runError;
        String finishedSaveError = saveError;
        ui.execute(() -> {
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

    private void dispatch(Event event) {
        if (listener != null) {
            listener.onSessionEvent(event);
        }
    }

    public static String describe(Throwable ex) {
        String message = ex.getMessage();
        return message != null && !message.trim().isEmpty() ? message : ex.getClass().getSimpleName();
    }
}
