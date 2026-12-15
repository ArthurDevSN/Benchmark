package io.github.hardwarebenchmark.java.desktop;

import io.github.hardwarebenchmark.java.desktop.cli.Cli;
import io.github.hardwarebenchmark.java.desktop.cli.UsageException;
import io.github.hardwarebenchmark.java.desktop.ui.DesktopApp;

import java.awt.GraphicsEnvironment;
import java.util.Collections;

/** Entry point: the window without a command (or with {@code gui}), the command line otherwise. */
public final class DesktopMain {
    private DesktopMain() {
    }

    public static void main(String[] args) {
        Cli.Globals globals;
        try {
            globals = Cli.globals(args);
        } catch (UsageException ex) {
            System.err.println("error: " + ex.getMessage());
            System.exit(Cli.INVALID_USAGE);
            return;
        }
        boolean window = globals.rest.isEmpty() || (globals.rest.size() == 1 && globals.rest.get(0).equals("gui"));
        if (window && !GraphicsEnvironment.isHeadless()) {
            DesktopApp.launch(globals);
            return;
        }
        if (window && !globals.rest.isEmpty()) {
            System.err.println("error: no display is available, so the window cannot open; the command line works without one.");
            System.exit(Cli.ERROR);
            return;
        }
        int code = Cli.run(window ? new Cli.Globals(globals, Collections.<String>emptyList()) : globals);
        // After Ctrl+C the JVM is already shutting down: System.exit would block until the hooks end.
        if (!Cli.isShuttingDown()) {
            System.exit(code);
        }
    }
}
