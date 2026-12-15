package io.github.hardwarebenchmark.java;

import static org.junit.Assert.assertArrayEquals;
import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertNotNull;
import static org.junit.Assert.assertTrue;
import static org.junit.Assert.fail;
import static org.robolectric.Shadows.shadowOf;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.ContentResolver;
import android.content.Intent;
import android.database.Cursor;
import android.net.Uri;
import android.os.Looper;
import android.provider.OpenableColumns;
import android.view.View;
import android.view.ViewGroup;
import android.widget.Button;
import android.widget.TextView;

import io.github.hardwarebenchmark.java.core.BenchmarkCategory;
import io.github.hardwarebenchmark.java.core.BenchmarkMode;
import io.github.hardwarebenchmark.java.core.TestOutcome;
import io.github.hardwarebenchmark.java.core.TestResult;
import io.github.hardwarebenchmark.java.export.ReportProvider;
import io.github.hardwarebenchmark.java.gpu.GpuTestOptions;
import io.github.hardwarebenchmark.java.report.Json;
import io.github.hardwarebenchmark.java.report.ReportSerializer;
import io.github.hardwarebenchmark.java.run.BenchmarkRequest;
import io.github.hardwarebenchmark.java.run.BenchmarkRun;
import io.github.hardwarebenchmark.java.run.RunSession;
import io.github.hardwarebenchmark.java.run.RunStatus;
import io.github.hardwarebenchmark.java.ui.AppServices;

import org.junit.Test;
import org.junit.runner.RunWith;
import org.robolectric.Robolectric;
import org.robolectric.RobolectricTestRunner;
import org.robolectric.android.controller.ActivityController;
import org.robolectric.annotation.Config;
import org.robolectric.shadows.ShadowDialog;

import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileNotFoundException;
import java.io.IOException;
import java.io.InputStream;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.EnumSet;
import java.util.List;
import java.util.function.BooleanSupplier;

/** The screen on a simulated Android (Robolectric): options, a short real run, the saved report and how it leaves the app. */
@RunWith(RobolectricTestRunner.class)
@Config(sdk = 36)
public final class MainActivityTest {
    @Test
    public void shortRun_IsShown_Saved_Shared_AndExported() throws Exception {
        ActivityController<MainActivity> controller = Robolectric.buildActivity(MainActivity.class).setup();
        MainActivity activity = controller.get();
        RunSession session = AppServices.session();
        View root = activity.findViewById(android.R.id.content);

        waitFor(session::isDeviceReady);
        assertNotNull("the start-up hardware reading failed", session.device());
        assertTrue(hasText(root, "Standard"));
        assertTrue(hasText(root, "Storage"));
        assertTrue(hasText(root, "1080p (1920×1080)"));

        // A short run of two tests (the screen always runs the whole suite of the selected categories).
        BenchmarkRequest request = new BenchmarkRequest(EnumSet.of(BenchmarkCategory.Cpu, BenchmarkCategory.Memory), BenchmarkMode.Quick,
                GpuTestOptions.defaults(), false, null, Arrays.asList("cpu.st.integer", "mem.latency"), "robolectric");
        assertTrue(session.start(request));
        assertTrue(!button(root, "Start").isEnabled() && button(root, "Cancel").isEnabled());
        waitFor(() -> !session.isRunning());

        assertEquals(null, session.failure());
        BenchmarkRun run = session.lastRun();
        assertNotNull(run);
        assertEquals(RunStatus.Completed, run.status);
        assertEquals(2, run.tests.size());
        for (TestResult test : run.tests) {
            assertEquals(test.definition.id + ": " + test.outcomeMessage, TestOutcome.Completed, test.outcome);
            assertNotNull(test.definition.id, test.score);
        }
        assertTrue(hasText(root, "Results"));
        assertTrue(hasText(root, "Integer arithmetic (single-core)"));
        assertTrue(hasText(root, "Memory latency (random access)"));
        assertTrue(hasText(root, "Overall"));
        assertTrue(button(root, "Start").isEnabled());

        // The report is saved in the .NET format, sealed with the same hash.
        File report = session.lastReport();
        assertNotNull(session.saveFailure(), report);
        byte[] saved = Files.readAllBytes(report.toPath());
        Json.Obj document = (Json.Obj) Json.parse(new String(saved, StandardCharsets.UTF_8));
        assertEquals("hb-report", document.getString("format"));
        assertTrue(document.getString("generator").startsWith("HardwareBenchmark Java "));
        Json.Obj savedRun = (Json.Obj) document.getList("runs").get(0);
        assertEquals(run.integrityHash, ReportSerializer.hashOf(savedRun));
        assertTrue("the private directory is written as ~", !new String(saved, StandardCharsets.UTF_8).contains(activity.getFilesDir().getAbsolutePath()));

        // Share: a chooser around ACTION_SEND with a readable content URI served by the report provider.
        button(root, "Share").performClick();
        Intent chooser = shadowOf(activity).getNextStartedActivity();
        assertEquals(Intent.ACTION_CHOOSER, chooser.getAction());
        Intent send = chooser.getParcelableExtra(Intent.EXTRA_INTENT, Intent.class);
        assertEquals(Intent.ACTION_SEND, send.getAction());
        assertEquals("application/json", send.getType());
        assertTrue((send.getFlags() & Intent.FLAG_GRANT_READ_URI_PERMISSION) != 0);
        Uri uri = send.getParcelableExtra(Intent.EXTRA_STREAM, Uri.class);
        assertEquals("content://io.github.hardwarebenchmark.java.reports/" + report.getName(), uri.toString());

        Robolectric.setupContentProvider(ReportProvider.class, "io.github.hardwarebenchmark.java.reports");
        ContentResolver resolver = activity.getContentResolver();
        try (InputStream in = resolver.openInputStream(uri)) {
            assertArrayEquals(saved, readAll(in));
        }
        try (Cursor cursor = resolver.query(uri, null, null, null, null)) {
            assertNotNull(cursor);
            assertTrue(cursor.moveToFirst());
            assertEquals(report.getName(), cursor.getString(cursor.getColumnIndexOrThrow(OpenableColumns.DISPLAY_NAME)));
            assertEquals(saved.length, cursor.getLong(cursor.getColumnIndexOrThrow(OpenableColumns.SIZE)));
        }
        assertEquals("application/json", resolver.getType(uri));
        for (String other : new String[] {"..%2Fshared_prefs%2Fsettings.xml", "settings.xml", report.getName() + "/x"}) {
            try (InputStream ignored = resolver.openInputStream(Uri.parse("content://io.github.hardwarebenchmark.java.reports/" + other))) {
                fail("served " + other);
            } catch (FileNotFoundException expected) {
                // only saved reports are served
            }
        }
        try {
            resolver.openOutputStream(uri);
            fail("a report could be written through the provider");
        } catch (SecurityException expected) {
            // read-only
        }

        // Save as…: the document picker returns a destination, the report is copied there.
        button(root, "Save as…").performClick();
        Intent create = shadowOf(activity).getNextStartedActivity();
        assertEquals(Intent.ACTION_CREATE_DOCUMENT, create.getAction());
        assertEquals(report.getName(), create.getStringExtra(Intent.EXTRA_TITLE));
        File destination = new File(activity.getCacheDir(), "exported.json");
        shadowOf(activity).receiveResult(create, Activity.RESULT_OK, new Intent().setData(Uri.fromFile(destination)));
        waitFor(() -> destination.length() == saved.length);
        assertArrayEquals(saved, Files.readAllBytes(destination.toPath()));

        // Saved reports: the list offers the report.
        button(root, "Saved reports").performClick();
        AlertDialog dialog = (AlertDialog) ShadowDialog.getLatestDialog();
        assertNotNull(dialog);
        assertEquals(report.getName(), dialog.getListView().getAdapter().getItem(0));
        dialog.dismiss();

        controller.pause().stop().destroy();
    }

    @Test
    @Config(qualifiers = "pt-rBR")
    public void portugueseScreen_UsesTheDotNetNames() {
        ActivityController<MainActivity> controller = Robolectric.buildActivity(MainActivity.class).setup();
        View root = controller.get().findViewById(android.R.id.content);
        assertTrue(hasText(root, "Iniciar"));
        assertTrue(hasText(root, "Rápido"));
        assertTrue(hasText(root, "Padrão"));
        assertTrue(hasText(root, "Memória"));
        assertTrue(hasText(root, "Armazenamento"));
        assertTrue(hasText(root, "Alto"));
        assertTrue(hasText(root, "Relatórios salvos"));
        controller.pause().stop().destroy();
    }

    private static void waitFor(BooleanSupplier condition) throws InterruptedException {
        long deadline = System.nanoTime() + 180_000_000_000L;
        while (!condition.getAsBoolean()) {
            shadowOf(Looper.getMainLooper()).idle();
            if (condition.getAsBoolean()) {
                return;
            }
            if (System.nanoTime() > deadline) {
                fail("timed out");
            }
            Thread.sleep(20);
        }
        shadowOf(Looper.getMainLooper()).idle();
    }

    private static List<TextView> textViews(View view, List<TextView> found) {
        if (view instanceof TextView) {
            found.add((TextView) view);
        }
        if (view instanceof ViewGroup) {
            ViewGroup group = (ViewGroup) view;
            for (int i = 0; i < group.getChildCount(); i++) {
                textViews(group.getChildAt(i), found);
            }
        }
        return found;
    }

    private static boolean hasText(View root, String text) {
        for (TextView view : textViews(root, new ArrayList<>())) {
            if (view.isShown() && view.getText().toString().contains(text)) {
                return true;
            }
        }
        // Spinners show their items through adapters.
        return spinnerHasItem(root, text);
    }

    private static boolean spinnerHasItem(View view, String text) {
        if (view instanceof android.widget.Spinner) {
            android.widget.SpinnerAdapter adapter = ((android.widget.Spinner) view).getAdapter();
            for (int i = 0; adapter != null && i < adapter.getCount(); i++) {
                if (String.valueOf(adapter.getItem(i)).contains(text)) {
                    return true;
                }
            }
        }
        if (view instanceof ViewGroup) {
            ViewGroup group = (ViewGroup) view;
            for (int i = 0; i < group.getChildCount(); i++) {
                if (spinnerHasItem(group.getChildAt(i), text)) {
                    return true;
                }
            }
        }
        return false;
    }

    private static Button button(View root, String text) {
        for (TextView view : textViews(root, new ArrayList<>())) {
            if (view instanceof Button && view.isShown() && view.getText().toString().equals(text)) {
                return (Button) view;
            }
        }
        throw new AssertionError("no button " + text);
    }

    private static byte[] readAll(InputStream in) throws IOException {
        ByteArrayOutputStream out = new ByteArrayOutputStream();
        byte[] buffer = new byte[8192];
        int read;
        while ((read = in.read(buffer)) > 0) {
            out.write(buffer, 0, read);
        }
        return out.toByteArray();
    }
}
