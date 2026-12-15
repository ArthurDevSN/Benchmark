package io.github.hardwarebenchmark.java.desktop.cli;

import io.github.hardwarebenchmark.java.core.BenchmarkCategory;
import io.github.hardwarebenchmark.java.core.BenchmarkMode;
import io.github.hardwarebenchmark.java.core.CancellationToken;
import io.github.hardwarebenchmark.java.core.TestOutcome;
import io.github.hardwarebenchmark.java.core.ThreadingMode;
import io.github.hardwarebenchmark.java.core.WorkloadClass;
import io.github.hardwarebenchmark.java.desktop.DesktopServices;
import io.github.hardwarebenchmark.java.desktop.platform.DesktopPlatform;
import io.github.hardwarebenchmark.java.gpu.GpuApi;
import io.github.hardwarebenchmark.java.gpu.GpuQualityPreset;
import io.github.hardwarebenchmark.java.gpu.GpuResolution;
import io.github.hardwarebenchmark.java.gpu.GpuTestOptions;
import io.github.hardwarebenchmark.java.report.Json;
import io.github.hardwarebenchmark.java.report.ReportSerializer;
import io.github.hardwarebenchmark.java.report.ReportStore;
import io.github.hardwarebenchmark.java.run.BenchmarkOrchestrator;
import io.github.hardwarebenchmark.java.run.BenchmarkOrchestrator.PlannedTest;
import io.github.hardwarebenchmark.java.run.BenchmarkProgress;
import io.github.hardwarebenchmark.java.run.BenchmarkRequest;
import io.github.hardwarebenchmark.java.run.BenchmarkRun;
import io.github.hardwarebenchmark.java.run.RunStatus;
import io.github.hardwarebenchmark.java.storage.StorageTestOptions;

import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.OutputStream;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collections;
import java.util.EnumSet;
import java.util.HashSet;
import java.util.List;
import java.util.Locale;
import java.util.Set;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.TimeUnit;
import java.util.function.Consumer;

/**
 * The command line, as the .NET CLI: {@code run}, {@code info}, plus {@code reports} (the saved reports, the Java
 * app's history) and {@code gui}. Results go to stdout in English with invariant numbers; progress and errors go to
 * stderr. The exit codes are the .NET ones.
 */
public final class Cli {
    public static final int SUCCESS = 0;
    public static final int ERROR = 1;
    public static final int INVALID_USAGE = 2;
    /** The run finished with failed tests or missing categories. */
    public static final int INCOMPLETE = 3;
    public static final int CANCELLED = 130;

    private static final String[] CATEGORY_NAMES = {"cpu", "gpu", "memory", "storage", "all"};

    /** Set by the Ctrl+C hook: the JVM is shutting down and must not be asked to exit again. */
    private static volatile boolean shuttingDown;

    private Cli() {
    }

    /** True once Ctrl+C (or SIGTERM) started the JVM's shutdown: {@code System.exit} would then block. */
    public static boolean isShuttingDown() {
        return shuttingDown;
    }

    /** What the global options asked for, read before the command runs. */
    public static final class Globals {
        public final String dataDirectory;
        public final boolean verbose;
        /** "en", "pt-BR" or null (system language): the language of the window. */
        public final String language;
        public final List<String> rest;

        public Globals(String dataDirectory, boolean verbose, String language, List<String> rest) {
            this.dataDirectory = dataDirectory;
            this.verbose = verbose;
            this.language = language;
            this.rest = Collections.unmodifiableList(new ArrayList<>(rest));
        }

        /** The same global options with other command tokens. */
        public Globals(Globals other, List<String> rest) {
            this(other.dataDirectory, other.verbose, other.language, rest);
        }
    }

    /** Removes the global options (accepted anywhere, as .NET's recursive options) from the tokens. */
    public static Globals globals(String[] args) throws UsageException {
        List<String> rest = new ArrayList<>();
        String dataDirectory = null;
        String language = null;
        boolean verbose = false;
        for (int i = 0; i < args.length; i++) {
            String token = args[i];
            String name = token;
            String inline = null;
            int equals = token.indexOf('=');
            if (token.startsWith("--") && equals > 2) {
                name = token.substring(0, equals);
                inline = token.substring(equals + 1);
            }
            switch (name) {
                case "--data-dir":
                case "--language": {
                    String value = inline;
                    if (value == null) {
                        if (i + 1 >= args.length) {
                            throw new UsageException("Required argument missing for option: '" + name + "'.");
                        }
                        value = args[++i];
                    }
                    if (name.equals("--data-dir")) {
                        dataDirectory = value;
                    } else if (value.equalsIgnoreCase("en") || value.equalsIgnoreCase("pt-BR")) {
                        language = value.equalsIgnoreCase("en") ? "en" : "pt-BR";
                    } else {
                        throw new UsageException("Argument '" + value + "' not recognized for --language. Must be one of: en, pt-BR.");
                    }
                    break;
                }
                case "--verbose":
                case "-v":
                    verbose = true;
                    break;
                default:
                    rest.add(token);
                    break;
            }
        }
        return new Globals(dataDirectory, verbose, language, rest);
    }

    /** Runs a command; returns the exit code. The window ({@code gui}) is opened by the caller. */
    public static int run(Globals globals) {
        ConsoleUi.initialize();
        List<String> tokens = globals.rest;
        if (tokens.isEmpty() || tokens.get(0).equals("--help") || tokens.get(0).equals("-h") || tokens.get(0).equals("-?")
                || tokens.get(0).equals("help")) {
            printHelp(tokens.size() > 1 ? tokens.get(1) : null);
            return SUCCESS;
        }
        if (tokens.get(0).equals("--version")) {
            ConsoleUi.out().println("HardwareBenchmark Java " + io.github.hardwarebenchmark.java.desktop.platform.DesktopRuntime.APP_VERSION);
            return SUCCESS;
        }
        String command = tokens.get(0);
        List<String> rest = tokens.subList(1, tokens.size());
        if (rest.contains("--help") || rest.contains("-h") || rest.contains("-?")) {
            printHelp(command);
            return SUCCESS;
        }
        if (globals.dataDirectory != null) {
            DesktopServices.setDataDirectory(new File(globals.dataDirectory));
        }
        try {
            switch (command) {
                case "run":
                    return runCommand(rest, globals.verbose);
                case "info":
                    return InfoCommand.run(new Arguments().flag("--json").parse(rest));
                case "reports":
                    new Arguments().parse(rest);
                    return reportsCommand();
                default:
                    throw new UsageException("Unrecognized command or argument '" + command + "'.");
            }
        } catch (UsageException ex) {
            ConsoleUi.error(ex.getMessage());
            ConsoleUi.note("Run 'hardwarebenchmark-java --help' for the commands and options.");
            return INVALID_USAGE;
        } catch (RuntimeException | IOException ex) {
            ConsoleUi.error(describe(ex));
            if (globals.verbose) {
                ex.printStackTrace();
            }
            return ERROR;
        }
    }

    // ------------------------------------------------------------------ run

    private static int runCommand(List<String> tokens, boolean verbose) throws UsageException, IOException {
        Arguments arguments = new Arguments()
                .option("--preset", "--mode")
                .option("--output", "-o")
                .option("--format")
                .flag("--json")
                .option("--threads")
                .option("--storage-path")
                .option("--storage-size-mib")
                .flag("--os-cache")
                .option("--gpu-preset")
                .option("--resolution")
                .option("--gpu-api")
                .flag("--allow-software-renderer")
                .option("--filter")
                .flag("--list")
                .flag("--no-save")
                .option("--notes")
                .parse(tokens);
        if (arguments.positional().isEmpty()) {
            throw new UsageException("Required argument missing for command: 'run' (categories: cpu, gpu, memory, storage or all).");
        }
        Set<BenchmarkCategory> categories = EnumSet.noneOf(BenchmarkCategory.class);
        for (String name : arguments.positional()) {
            switch (choose(name, "categories", CATEGORY_NAMES)) {
                case "cpu":
                    categories.add(BenchmarkCategory.Cpu);
                    break;
                case "gpu":
                    categories.add(BenchmarkCategory.Gpu);
                    break;
                case "memory":
                    categories.add(BenchmarkCategory.Memory);
                    break;
                case "storage":
                    categories.add(BenchmarkCategory.Storage);
                    break;
                default:
                    categories.addAll(EnumSet.allOf(BenchmarkCategory.class));
                    break;
            }
        }
        String preset = arguments.choice("--preset", "quick", "standard", "extended");
        BenchmarkMode mode = preset == null ? BenchmarkMode.Standard
                : preset.equals("quick") ? BenchmarkMode.Quick : preset.equals("extended") ? BenchmarkMode.Extended : BenchmarkMode.Standard;
        Integer threads = arguments.integer("--threads", 1, 4096);
        Integer storageMiB = arguments.integer("--storage-size-mib", 64, 65536);
        String format = arguments.choice("--format", "json", "csv", "html", "pdf");
        String output = arguments.value("--output");
        if (output != null || format != null) {
            String extension = output == null ? "" : output.toLowerCase(Locale.ROOT).replaceAll("^.*(\\.[^./\\\\]*)$", "$1");
            boolean json = format != null ? format.equals("json") : extension.equals(".json");
            if (!json) {
                throw new UsageException("Unknown export format for '" + (output != null ? output : format)
                        + "'. The Java version writes .json reports (the .NET app imports them and exports CSV, HTML or PDF).");
            }
            if (output == null) {
                throw new UsageException("--format needs --output.");
            }
        }
        String storagePath = arguments.value("--storage-path");
        GpuTestOptions gpu = gpuOptions(arguments);
        BenchmarkRequest request = new BenchmarkRequest(categories, mode, gpu,
                new StorageTestOptions(storagePath, storageMiB == null ? null : ((long) storageMiB) << 20, !arguments.has("--os-cache")),
                threads, arguments.values("--filter"), arguments.value("--notes"));

        DesktopServices.initialize();
        DesktopPlatform platform = DesktopServices.platform();
        Consumer<String> log = verbose ? message -> ConsoleUi.note("[log] " + message) : message -> { };
        BenchmarkOrchestrator orchestrator = new BenchmarkOrchestrator(platform, DesktopServices.scoring(), log);
        if (arguments.has("--list")) {
            printPlan(orchestrator.describePlan(request), request);
            return SUCCESS;
        }
        if (storagePath != null && !new File(storagePath).isDirectory()) {
            ConsoleUi.error("The storage target folder does not exist: " + storagePath);
            return INVALID_USAGE;
        }

        List<String> names = new ArrayList<>();
        for (BenchmarkCategory category : request.categories) {
            names.add(category.name());
        }
        ConsoleUi.note("Running " + String.join(", ", names) + " benchmarks (" + mode + " mode). Press Ctrl+C to cancel.");
        CancellationToken token = new CancellationToken();
        CountDownLatch finished = new CountDownLatch(1);
        Thread hook = new Thread(() -> {
            shuttingDown = true;
            token.cancel();
            try {
                // Up to 30 s to stop the workers, delete the test files and print what was measured.
                finished.await(30, TimeUnit.SECONDS);
            } catch (InterruptedException ignored) {
                Thread.currentThread().interrupt();
            }
        }, "hb-cancel");
        Runtime.getRuntime().addShutdownHook(hook);
        try {
            BenchmarkRun run = orchestrator.run(request, Cli::showProgress, token);
            ConsoleUi.clearStatus();
            if (arguments.has("--json")) {
                ConsoleUi.out().println(Json.write(ReportSerializer.toJson(run)));
            } else {
                RunPrinter.print(run);
            }
            // The rest must complete even after Ctrl+C: the run is already measured.
            if (run.status == RunStatus.Cancelled) {
                ConsoleUi.note("The run was cancelled: it is not saved.");
            } else if (!arguments.has("--no-save")) {
                try {
                    File saved = DesktopServices.reports().save(run, DesktopServices.generator());
                    ConsoleUi.note("Saved: " + saved.getAbsolutePath());
                } catch (IOException ex) {
                    ConsoleUi.error("The result could not be saved: " + describe(ex));
                }
            }
            if (output != null && !export(run, output)) {
                return INVALID_USAGE;
            }
            switch (run.status) {
                case Completed:
                    return SUCCESS;
                case Cancelled:
                    return CANCELLED;
                default:
                    return INCOMPLETE;
            }
        } finally {
            finished.countDown();
            if (!shuttingDown) {
                try {
                    Runtime.getRuntime().removeShutdownHook(hook);
                } catch (IllegalStateException ignored) {
                    // the JVM is shutting down
                }
            }
        }
    }

    static GpuTestOptions gpuOptions(Arguments arguments) throws UsageException {
        GpuTestOptions defaults = GpuTestOptions.defaults();
        String presetName = arguments.choice("--gpu-preset", "low", "medium", "high", "ultra", "extreme");
        GpuQualityPreset preset = defaults.preset;
        if (presetName != null) {
            for (GpuQualityPreset value : GpuQualityPreset.values()) {
                if (value.name().equalsIgnoreCase(presetName)) {
                    preset = value;
                }
            }
        }
        GpuResolution resolution = defaults.resolution;
        String resolutionText = arguments.value("--resolution");
        if (resolutionText != null) {
            resolution = GpuResolution.parse(resolutionText);
            if (resolution == null) {
                throw new UsageException("--resolution must be 720p, 1080p, 1440p, 4k or 8k.");
            }
        }
        String api = arguments.choice("--gpu-api", "auto", "opengl", "opengles");
        GpuApi preferred = api == null || api.equals("auto") ? null : GpuApi.parse(api);
        return new GpuTestOptions(preset, resolution, arguments.has("--allow-software-renderer"), preferred);
    }

    private static String choose(String value, String what, String[] allowed) throws UsageException {
        for (String candidate : allowed) {
            if (candidate.equalsIgnoreCase(value)) {
                return candidate;
            }
        }
        throw new UsageException("Argument '" + value + "' not recognized for " + what + ". Must be one of: " + String.join(", ", allowed) + ".");
    }

    private static void showProgress(BenchmarkProgress progress) {
        if (progress.completedTest != null) {
            List<String> row = RunPrinter.row(progress.completedTest);
            String value = progress.completedTest.outcome == TestOutcome.Completed
                    ? row.get(2) + " " + row.get(3) + " (CV " + row.get(4) + ", " + row.get(5) + ")"
                    : progress.completedTest.outcome + ": " + progress.completedTest.outcomeMessage;
            ConsoleUi.note("  [" + progress.testIndex + "/" + progress.testCount + "] " + row.get(0) + ": " + value);
            return;
        }
        if (progress.phase == BenchmarkProgress.Phase.Running) {
            String eta = progress.remainingSeconds != null ? " · ETA " + Formats.duration(progress.remainingSeconds) : "";
            ConsoleUi.status("[" + progress.testIndex + "/" + progress.testCount + "] " + Formats.percent(progress.overallFraction) + " · "
                    + progress.currentTestName + " " + Formats.percent(progress.testFraction) + " · " + Formats.duration(progress.elapsedSeconds) + eta);
        } else if (progress.message != null) {
            ConsoleUi.status(progress.message + "…");
        }
    }

    private static void printPlan(List<PlannedTest> plan, BenchmarkRequest request) {
        ConsoleUi.heading(plan.size() + " tests (" + request.mode + " mode)");
        List<List<String>> rows = new ArrayList<>();
        for (PlannedTest test : plan) {
            rows.add(Arrays.asList(
                    test.definition.id,
                    Integer.toString(test.definition.version),
                    test.definition.name,
                    test.definition.threading == ThreadingMode.SingleThread ? "single" : "multi",
                    test.definition.workloadClass == WorkloadClass.Portable ? "portable" : "accelerated (" + test.definition.variant + ")",
                    test.definition.scoreKind != null ? test.definition.scoreKind.name() : "-",
                    test.availability.supported ? "yes" : "no: " + test.availability.reason));
        }
        ConsoleUi.table(Arrays.asList("Id", "Version", "Name", "Threading", "Class", "Score", "Available"), rows, Collections.<Integer>emptySet());
    }

    /** Writes the run as a one-run hb-report (.json), through a temporary file. */
    private static boolean export(BenchmarkRun run, String path) {
        File target = new File(path).getAbsoluteFile();
        File parent = target.getParentFile();
        if (parent != null && !parent.isDirectory() && !parent.mkdirs() && !parent.isDirectory()) {
            ConsoleUi.error("Export failed: could not create " + parent.getPath() + ".");
            return false;
        }
        File temporary = new File(target.getPath() + ".partial");
        String document = ReportSerializer.write(Collections.singletonList(run), DesktopServices.generator(), System.currentTimeMillis());
        try (OutputStream out = new FileOutputStream(temporary)) {
            out.write(document.getBytes(StandardCharsets.UTF_8));
        } catch (IOException ex) {
            //noinspection ResultOfMethodCallIgnored
            temporary.delete();
            ConsoleUi.error("Export failed: " + describe(ex));
            return false;
        }
        try {
            java.nio.file.Files.move(temporary.toPath(), target.toPath(), java.nio.file.StandardCopyOption.REPLACE_EXISTING);
        } catch (IOException ex) {
            //noinspection ResultOfMethodCallIgnored
            temporary.delete();
            ConsoleUi.error("Export failed: " + describe(ex));
            return false;
        }
        ConsoleUi.note("Report written: " + target.getPath() + " (Json)");
        return true;
    }

    // ------------------------------------------------------------------ reports

    private static int reportsCommand() {
        ReportStore store = DesktopServices.reports();
        List<File> files = store.list();
        ConsoleUi.heading("Saved reports (" + files.size() + ")");
        if (files.isEmpty()) {
            ConsoleUi.line("  None yet: 'run' saves every finished run here.");
        } else {
            List<List<String>> rows = new ArrayList<>();
            for (File file : files) {
                rows.add(Arrays.asList(file.getName(), Formats.bytes(file.length())));
            }
            ConsoleUi.table(Arrays.asList("File", "Size"), rows, new HashSet<>(Collections.singletonList(1)));
        }
        try {
            ConsoleUi.keyValue("Folder", store.directory().getAbsolutePath());
        } catch (IOException ex) {
            ConsoleUi.keyValue("Folder", null);
        }
        return SUCCESS;
    }

    // ------------------------------------------------------------------ help

    private static void printHelp(String command) {
        StringBuilder help = new StringBuilder();
        if ("run".equals(command)) {
            help.append("Usage: hardwarebenchmark-java run <categories>... [options]\n\n")
                    .append("Run benchmarks. Progress goes to stderr, results to stdout.\n\n")
                    .append("Arguments:\n")
                    .append("  <categories>                   What to measure: cpu, gpu, memory, storage or all (several can be given).\n\n")
                    .append("Options:\n")
                    .append("  --preset, --mode <mode>        quick, standard or extended (default: standard).\n")
                    .append("  -o, --output <file>            Also write the result to a .json report (re-importable by the .NET app).\n")
                    .append("  --format json                  Report format (default: from the file extension).\n")
                    .append("  --json                         Print the complete result as JSON on stdout instead of tables.\n")
                    .append("  --threads <n>                  Worker threads of multi-threaded tests (default: all logical processors).\n")
                    .append("  --storage-path <folder>        Folder on the drive to test. The app creates its own subfolder there and deletes it\n")
                    .append("                                 at the end; existing files are never read or changed. Default: the app's data folder.\n")
                    .append("  --storage-size-mib <n>         Size of the storage test file in MiB, 64 to 65536 (default: depends on the preset).\n")
                    .append("  --os-cache                     Do not bypass the operating system file cache in storage tests.\n")
                    .append("  --gpu-preset <preset>          low, medium, high, ultra or extreme (default: high). Scores are defined for high at 1080p.\n")
                    .append("  --resolution <resolution>      GPU render resolution (offscreen): 720p, 1080p, 1440p, 4k or 8k (default: 1080p).\n")
                    .append("  --gpu-api <api>                auto, opengl or opengles (default: auto). An explicit API is never replaced by another one.\n")
                    .append("  --allow-software-renderer      Run the GPU workloads on a software renderer (llvmpipe, WARP...): never scored.\n")
                    .append("  --filter <prefixes>            Only run tests whose id starts with one of these prefixes (repeatable or comma separated).\n")
                    .append("  --list                         List the tests that would run and whether this device supports them, then exit.\n")
                    .append("  --no-save                      Do not save the result in the reports folder.\n")
                    .append("  --notes <text>                 Note stored with the result.\n");
        } else if ("info".equals(command)) {
            help.append("Usage: hardwarebenchmark-java info [--json]\n\n")
                    .append("Show hardware and system information (values the platform does not expose are shown as unavailable).\n\n")
                    .append("Options:\n")
                    .append("  --json                         Print the hardware description as JSON.\n");
        } else {
            help.append("HardwareBenchmark Java — the Java version of the HardwareBenchmark engine (same tests, same scores, reports in the\n")
                    .append("format of the .NET app).\n")
                    .append("Units: MB/s and GB/s are decimal (10^6 / 10^9 bytes per second), sizes in KiB/MiB/GiB are binary, latency in ns.\n")
                    .append("Scores (HBS model) are only comparable between runs with the same scoring model, mode and workload versions.\n\n")
                    .append("Usage: hardwarebenchmark-java [command] [options]\n\n")
                    .append("Without a command the window opens.\n\n")
                    .append("Commands:\n")
                    .append("  run <categories>...            Run benchmarks (see 'run --help').\n")
                    .append("  info                           Show hardware and system information.\n")
                    .append("  reports                        List the saved reports.\n")
                    .append("  gui                            Open the window.\n\n")
                    .append("Options:\n")
                    .append("  --data-dir <folder>            Folder for the saved reports and settings (default: the user's local application data\n")
                    .append("                                 folder, HardwareBenchmark/Java; or HARDWAREBENCHMARK_JAVA_DATA_DIR).\n")
                    .append("  --language <en|pt-BR>          Language of the window (default: the saved choice, else the system language).\n")
                    .append("  -v, --verbose                  Print diagnostic logs to stderr.\n")
                    .append("  --version                      Show the version.\n")
                    .append("  -h, --help                     Show this help.\n\n")
                    .append("Exit codes: 0 success, 1 error, 2 invalid usage, 3 incomplete run, 130 cancelled.\n");
        }
        ConsoleUi.out().print(help);
        ConsoleUi.out().flush();
    }

    static String describe(Throwable ex) {
        String message = ex.getMessage();
        return message != null && !message.trim().isEmpty() ? message : ex.getClass().getSimpleName();
    }
}
