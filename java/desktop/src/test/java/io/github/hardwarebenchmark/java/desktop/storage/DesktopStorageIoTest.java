package io.github.hardwarebenchmark.java.desktop.storage;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertNotNull;
import static org.junit.Assert.assertTrue;
import static org.junit.Assert.fail;

import io.github.hardwarebenchmark.java.desktop.platform.HostOs;
import io.github.hardwarebenchmark.java.storage.CacheBypassMode;
import io.github.hardwarebenchmark.java.storage.IoBuffer;
import io.github.hardwarebenchmark.java.storage.IoHandle;

import java.io.File;
import java.io.IOException;
import java.nio.channels.ClosedChannelException;
import java.nio.file.FileAlreadyExistsException;
import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.BrokenBarrierException;
import java.util.concurrent.CyclicBarrier;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.TimeoutException;
import java.util.concurrent.atomic.AtomicReference;

import org.junit.Assume;
import org.junit.Rule;
import org.junit.Test;
import org.junit.rules.TemporaryFolder;

/** The JDK file channels behind the storage tests: direct I/O when the file system allows it, one channel per thread. */
public final class DesktopStorageIoTest {
    private static final int SIZE = 64 * 1024;

    @Rule
    public final TemporaryFolder folder = new TemporaryFolder();

    @Test
    public void writesAndReadsBack_WithOrWithoutTheCache() throws Exception {
        DesktopStorageIo io = new DesktopStorageIo(HostOs.current());
        assertTrue("this JDK has jdk.unsupported", io.supportsBypass());
        File file = new File(folder.getRoot(), "data.bin");
        try (IoBuffer out = io.allocate(SIZE); IoBuffer in = io.allocate(SIZE)) {
            assertTrue(out.aligned);
            for (int i = 0; i < SIZE; i++) {
                out.buffer.put(i, (byte) (i * 31 + 7));
            }
            try (IoHandle handle = io.createNew(file, true)) {
                // A file system without O_DIRECT (tmpfs...) falls back to the cache: either way the data must round-trip.
                assertTrue(handle.mode == CacheBypassMode.None || handle.mode == io.bypassMode());
                out.buffer.clear();
                handle.write(out.buffer, 0);
                handle.sync();
            }
            assertEquals(SIZE, file.length());
            try (IoHandle handle = io.open(file, false, true)) {
                in.buffer.clear();
                int total = 0;
                while (total < SIZE) {
                    in.buffer.position(total);
                    int read = handle.read(in.buffer, total);
                    assertTrue(read > 0);
                    total += read;
                }
            }
            for (int i = 0; i < SIZE; i++) {
                assertEquals("byte " + i, out.buffer.get(i), in.buffer.get(i));
            }
        }
    }

    @Test(expected = FileAlreadyExistsException.class)
    public void createNew_RefusesAnExistingFile() throws Exception {
        File file = folder.newFile("exists.bin");
        new DesktopStorageIo(HostOs.current()).createNew(file, true).close();
    }

    @Test
    public void oneChannelPerThread_ReusedWhenAThreadEnds() throws Exception {
        DesktopStorageIo io = new DesktopStorageIo(HostOs.current());
        File file = new File(folder.getRoot(), "shared.bin");
        try (IoBuffer buffer = io.allocate(SIZE); IoHandle created = io.createNew(file, false)) {
            buffer.buffer.clear();
            created.write(buffer.buffer, 0);
        }
        DesktopStorageIo.ChannelHandle handle = (DesktopStorageIo.ChannelHandle) io.open(file, false, false);
        try {
            assertEquals(1, handle.channelCount());
            readFromThreads(io, handle, 4);
            assertEquals(5, handle.channelCount());
            // The four threads ended: the next ones take their channels instead of opening more descriptors.
            readFromThreads(io, handle, 4);
            assertEquals(5, handle.channelCount());
        } finally {
            handle.close();
        }
        AtomicReference<Throwable> failure = new AtomicReference<>();
        Thread late = new Thread(() -> {
            try (IoBuffer buffer = io.allocate(4096)) {
                handle.read(buffer.buffer, 0);
            } catch (Throwable error) {
                failure.set(error);
            }
        });
        late.start();
        late.join();
        assertTrue(String.valueOf(failure.get()), failure.get() instanceof ClosedChannelException);
    }

    @Test
    public void dropCache_OnLinux() throws Exception {
        Assume.assumeTrue(HostOs.current() == HostOs.LINUX);
        DesktopStorageIo io = new DesktopStorageIo(HostOs.LINUX);
        File file = new File(folder.getRoot(), "cached.bin");
        try (IoBuffer buffer = io.allocate(SIZE); IoHandle handle = io.createNew(file, false)) {
            buffer.buffer.clear();
            handle.write(buffer.buffer, 0);
            assertTrue("posix_fadvise(DONTNEED) through LWJGL", io.dropCache(handle));
        }
        assertNotNull(io.fileSystemType(folder.getRoot()));
    }

    @Test
    public void otherSystems_NameTheirBypassAndDoNotDropTheCache() throws Exception {
        assertEquals(CacheBypassMode.WindowsNoBuffering, new DesktopStorageIo(HostOs.WINDOWS).bypassMode());
        assertEquals(CacheBypassMode.AppleNoCache, new DesktopStorageIo(HostOs.MACOS).bypassMode());
        assertEquals(CacheBypassMode.LinuxODirect, new DesktopStorageIo(HostOs.LINUX).bypassMode());
        DesktopStorageIo windows = new DesktopStorageIo(HostOs.WINDOWS);
        File file = new File(folder.getRoot(), "windows.bin");
        try (IoHandle handle = windows.createNew(file, false)) {
            assertFalse(windows.dropCache(handle));
        }
    }

    private static void readFromThreads(DesktopStorageIo io, IoHandle handle, int count) throws Exception {
        List<Thread> threads = new ArrayList<>();
        AtomicReference<Throwable> failure = new AtomicReference<>();
        // Every thread holds its channel until all have read: none ends early and hands its channel to the next one.
        CyclicBarrier allRead = new CyclicBarrier(count);
        for (int i = 0; i < count; i++) {
            final int index = i;
            threads.add(new Thread(() -> {
                try (IoBuffer buffer = io.allocate(4096)) {
                    buffer.buffer.clear();
                    handle.read(buffer.buffer, index * 4096L);
                    allRead.await(30, TimeUnit.SECONDS);
                } catch (IOException | RuntimeException | InterruptedException | BrokenBarrierException | TimeoutException error) {
                    failure.set(error);
                }
            }));
        }
        for (Thread thread : threads) {
            thread.start();
        }
        for (Thread thread : threads) {
            thread.join();
        }
        if (failure.get() != null) {
            fail(String.valueOf(failure.get()));
        }
    }
}
