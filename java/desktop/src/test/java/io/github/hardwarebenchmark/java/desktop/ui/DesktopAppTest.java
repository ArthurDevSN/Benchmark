package io.github.hardwarebenchmark.java.desktop.ui;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertNotNull;
import static org.junit.Assert.assertNull;
import static org.junit.Assert.assertTrue;

import io.github.hardwarebenchmark.java.core.BenchmarkCategory;
import io.github.hardwarebenchmark.java.core.BenchmarkMode;
import io.github.hardwarebenchmark.java.core.TestOutcome;
import io.github.hardwarebenchmark.java.core.TestResult;
import io.github.hardwarebenchmark.java.desktop.DesktopServices;
import io.github.hardwarebenchmark.java.desktop.cli.Cli;
import io.github.hardwarebenchmark.java.gpu.GpuTestOptions;
import io.github.hardwarebenchmark.java.report.Json;
import io.github.hardwarebenchmark.java.report.ReportSerializer;
import io.github.hardwarebenchmark.java.run.BenchmarkRequest;
import io.github.hardwarebenchmark.java.run.BenchmarkRun;
import io.github.hardwarebenchmark.java.run.RunSession;
import io.github.hardwarebenchmark.java.run.RunStatus;

import org.junit.Assume;
import org.junit.Rule;
import org.junit.Test;
import org.junit.rules.TemporaryFolder;

import java.awt.Component;
import java.awt.Container;
import java.awt.GraphicsEnvironment;
import java.awt.image.BufferedImage;
import java.io.File;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.util.Arrays;
import java.util.Collections;
import java.util.EnumSet;
import java.util.concurrent.atomic.AtomicBoolean;
import java.util.concurrent.atomic.AtomicReference;
import javax.imageio.ImageIO;
import javax.swing.AbstractButton;
import javax.swing.JComboBox;
import javax.swing.JFrame;
import javax.swing.JLabel;
import javax.swing.SwingUtilities;
import javax.swing.text.JTextComponent;

/**
 * The window on a real display (Xvfb in CI): options, a short real run, the result and its saved report, and the
 * language switch. Skipped on a headless JVM. Screenshots go to build/screenshots.
 */
public final class DesktopAppTest {
    @Rule
    public final TemporaryFolder folder = new TemporaryFolder();

    @Test
    public void shortRun_IsShown_Saved_AndTranslated() throws Exception {
        Assume.assumeFalse("needs a display", GraphicsEnvironment.isHeadless());
        File data = folder.newFolder("data");
        // English as a saved choice (not --language, which locks the language for the session).
        Files.write(new File(data, "settings.properties").toPath(), "language=en\n".getBytes(StandardCharsets.UTF_8));
        Cli.Globals globals = new Cli.Globals(data.getAbsolutePath(), false, null, Collections.<String>emptyList());
        DesktopApp.prepare(globals);
        AtomicReference<DesktopApp> created = new AtomicReference<>();
        SwingUtilities.invokeAndWait(() -> created.set(DesktopApp.show(globals)));
        DesktopApp app = created.get();
        RunSession session = app.session();
        JFrame frame = app.frame();

        waitFor(() -> onEdt(session::isDeviceReady));
        assertNotNull("the start-up hardware reading failed", onEdt(session::device));
        assertTrue(onEdt(() -> hasText(frame, "Standard")));
        assertTrue(onEdt(() -> hasText(frame, "Storage")));
        assertTrue(onEdt(() -> hasText(frame, "Bypass the operating system cache")));
        assertTrue(onEdt(() -> hasComboItem(frame, "1080p (1920×1080)")));
        screenshot(frame, "desktop-start.png");

        // A short run of two tests (the window always runs the whole suite of the selected categories).
        BenchmarkRequest request = new BenchmarkRequest(EnumSet.of(BenchmarkCategory.Cpu, BenchmarkCategory.Memory), BenchmarkMode.Quick,
                GpuTestOptions.defaults(), false, null, Arrays.asList("cpu.st.integer", "mem.latency"), "desktop-test");
        assertTrue(onEdt(() -> session.start(request)));
        assertTrue(onEdt(() -> !button(frame, "Start").isEnabled() && button(frame, "Cancel").isEnabled()));
        waitFor(() -> onEdt(() -> !session.isRunning()));

        assertNull(onEdt(session::failure));
        BenchmarkRun run = onEdt(session::lastRun);
        assertNotNull(run);
        assertEquals(RunStatus.Completed, run.status);
        assertEquals(2, run.tests.size());
        for (TestResult test : run.tests) {
            assertEquals(test.definition.id + ": " + test.outcomeMessage, TestOutcome.Completed, test.outcome);
            assertNotNull(test.definition.id, test.score);
        }
        assertTrue(onEdt(() -> hasText(frame, "Results")));
        assertTrue(onEdt(() -> hasText(frame, "Integer arithmetic (single-core)")));
        assertTrue(onEdt(() -> hasText(frame, "Memory latency (random access)")));
        assertTrue(onEdt(() -> hasText(frame, "Overall")));
        assertTrue(onEdt(() -> button(frame, "Start").isEnabled()));

        // The report is saved in the .NET format, sealed with the same hash, without the home directory.
        File report = onEdt(session::lastReport);
        assertNotNull(onEdt(session::saveFailure), report);
        assertEquals(new File(DesktopServices.dataDirectory(), "reports"), report.getParentFile());
        String saved = new String(Files.readAllBytes(report.toPath()), StandardCharsets.UTF_8);
        Json.Obj document = (Json.Obj) Json.parse(saved);
        assertEquals("hb-report", document.getString("format"));
        assertTrue(document.getString("generator").startsWith("HardwareBenchmark Java "));
        Json.Obj savedRun = (Json.Obj) document.getList("runs").get(0);
        assertEquals(run.integrityHash, ReportSerializer.hashOf(savedRun));
        assertTrue(onEdt(() -> hasText(frame, "Saved as " + report.getName())));
        screenshot(frame, "desktop-results.png");

        // The language switch rebuilds the window in Portuguese, keeping the result.
        SwingUtilities.invokeAndWait(() -> combo(frame, "English").setSelectedIndex(2));
        assertTrue(onEdt(() -> hasText(frame, "Resultados")));
        assertTrue(onEdt(() -> hasText(frame, "Aritmética de inteiros (single-core)")));
        assertTrue(onEdt(() -> hasText(frame, "Latência de memória (acesso aleatório)")));
        assertTrue(onEdt(() -> hasText(frame, "Geral")));
        assertTrue(onEdt(() -> hasText(frame, "Iniciar")));
        screenshot(frame, "desktop-results-pt.png");
        assertTrue(new File(data, "settings.properties").isFile());
        SwingUtilities.invokeAndWait(frame::dispose);
    }

    private static <T> T onEdt(java.util.concurrent.Callable<T> action) throws Exception {
        AtomicReference<T> result = new AtomicReference<>();
        AtomicReference<Exception> failure = new AtomicReference<>();
        SwingUtilities.invokeAndWait(() -> {
            try {
                result.set(action.call());
            } catch (Exception ex) {
                failure.set(ex);
            }
        });
        if (failure.get() != null) {
            throw failure.get();
        }
        return result.get();
    }

    private interface Check {
        boolean get() throws Exception;
    }

    private static void waitFor(Check condition) throws Exception {
        long deadline = System.nanoTime() + 180_000_000_000L;
        while (!condition.get()) {
            if (System.nanoTime() > deadline) {
                throw new AssertionError("timed out");
            }
            Thread.sleep(50);
        }
    }

    private static boolean hasText(Container root, String text) {
        AtomicBoolean found = new AtomicBoolean();
        visit(root, component -> {
            String value = component instanceof JLabel ? ((JLabel) component).getText()
                    : component instanceof JTextComponent ? ((JTextComponent) component).getText()
                    : component instanceof AbstractButton ? ((AbstractButton) component).getText() : null;
            if (value != null && value.contains(text) && component.isShowing()) {
                found.set(true);
            }
        });
        return found.get();
    }

    private static boolean hasComboItem(Container root, String item) {
        AtomicBoolean found = new AtomicBoolean();
        visit(root, component -> {
            if (component instanceof JComboBox) {
                JComboBox<?> box = (JComboBox<?>) component;
                for (int i = 0; i < box.getItemCount(); i++) {
                    if (item.equals(String.valueOf(box.getItemAt(i)))) {
                        found.set(true);
                    }
                }
            }
        });
        return found.get();
    }

    private static AbstractButton button(Container root, String text) {
        AtomicReference<AbstractButton> found = new AtomicReference<>();
        visit(root, component -> {
            if (component instanceof AbstractButton && text.equals(((AbstractButton) component).getText())) {
                found.set((AbstractButton) component);
            }
        });
        assertNotNull("no button " + text, found.get());
        return found.get();
    }

    private static JComboBox<?> combo(Container root, String item) {
        AtomicReference<JComboBox<?>> found = new AtomicReference<>();
        visit(root, component -> {
            if (component instanceof JComboBox) {
                JComboBox<?> box = (JComboBox<?>) component;
                for (int i = 0; i < box.getItemCount(); i++) {
                    if (item.equals(String.valueOf(box.getItemAt(i)))) {
                        found.set(box);
                    }
                }
            }
        });
        assertNotNull("no combo box with " + item, found.get());
        return found.get();
    }

    private static void visit(Component component, java.util.function.Consumer<Component> action) {
        action.accept(component);
        if (component instanceof Container) {
            for (Component child : ((Container) component).getComponents()) {
                visit(child, action);
            }
        }
    }

    /** The whole window content, as tall as it needs to be (the frame is enlarged for the capture). */
    private static void screenshot(JFrame frame, String name) throws Exception {
        File directory = new File(System.getProperty("hb.screenshots", "build/screenshots"));
        if (!directory.isDirectory() && !directory.mkdirs()) {
            return;
        }
        SwingUtilities.invokeAndWait(() -> {
            frame.setSize(820, 1900);
            frame.validate();
        });
        Thread.sleep(300);
        AtomicReference<BufferedImage> image = new AtomicReference<>();
        SwingUtilities.invokeAndWait(() -> {
            BufferedImage capture = new BufferedImage(frame.getRootPane().getWidth(), frame.getRootPane().getHeight(), BufferedImage.TYPE_INT_RGB);
            java.awt.Graphics2D graphics = capture.createGraphics();
            graphics.setRenderingHint(java.awt.RenderingHints.KEY_TEXT_ANTIALIASING, java.awt.RenderingHints.VALUE_TEXT_ANTIALIAS_ON);
            frame.getRootPane().paint(graphics);
            graphics.dispose();
            image.set(capture);
        });
        ImageIO.write(image.get(), "png", new File(directory, name));
    }
}
