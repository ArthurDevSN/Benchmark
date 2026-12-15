package io.github.hardwarebenchmark.java.storage;

import android.annotation.SuppressLint;
import android.annotation.TargetApi;
import android.os.Build;
import android.os.SharedMemory;
import android.system.ErrnoException;
import android.system.Os;
import android.system.OsConstants;
import java.io.File;
import java.io.FileDescriptor;
import java.io.IOException;
import java.nio.ByteBuffer;
import java.util.Locale;

/**
 * File I/O through android.system.Os: positional pread / pwrite on a file descriptor, with O_DIRECT (whose value
 * OsConstants does not expose: it differs between ARM and x86) and page-aligned buffers from SharedMemory (Android
 * 8.1+). Android offers no posix_fadvise to apps, so the cache cannot be dropped: without O_DIRECT, results carry the
 * same "not scored" warning as in the .NET engine.
 */
public final class AndroidStorageIo implements StorageIo {
    private static final int MODE = OsConstants.S_IRUSR | OsConstants.S_IWUSR;

    /** O_DIRECT for this CPU family; 0 when unknown. */
    static int oDirect() {
        String arch = System.getProperty("os.arch", "").toLowerCase(Locale.ROOT);
        if (arch.startsWith("aarch64") || arch.startsWith("arm")) {
            return 0x10000;
        }
        if (arch.startsWith("x86") || arch.startsWith("i686") || arch.startsWith("i386") || arch.startsWith("amd64")) {
            return 0x4000;
        }
        return 0;
    }

    @Override
    public boolean supportsBypass() {
        return oDirect() != 0 && Build.VERSION.SDK_INT >= Build.VERSION_CODES.O_MR1;
    }

    @Override
    public String bypassUnavailableReason() {
        return "Cache bypass (O_DIRECT) needs page-aligned buffers, available to Java from Android 8.1: the OS cache is in use.";
    }

    @Override
    public IoHandle createNew(File path, boolean bypass) throws IOException {
        FileDescriptor created = open(path, OsConstants.O_RDWR | OsConstants.O_CREAT | OsConstants.O_EXCL);
        return withBypass(path, created, OsConstants.O_RDWR, bypass);
    }

    @Override
    public IoHandle createNewSynchronous(File path) throws IOException {
        return new OsHandle(open(path, OsConstants.O_WRONLY | OsConstants.O_CREAT | OsConstants.O_EXCL | OsConstants.O_SYNC), CacheBypassMode.None);
    }

    @Override
    public IoHandle open(File path, boolean write, boolean bypass) throws IOException {
        int access = write ? OsConstants.O_RDWR : OsConstants.O_RDONLY;
        return withBypass(path, open(path, access), access, bypass);
    }

    /**
     * Reopens the file with O_DIRECT (fcntl F_SETFL needs Android 11 from Java); keeps the plain descriptor when the
     * file system refuses direct I/O (EINVAL).
     */
    private IoHandle withBypass(File path, FileDescriptor plain, int access, boolean bypass) throws IOException {
        if (bypass && supportsBypass()) {
            try {
                FileDescriptor direct = Os.open(path.getPath(), access | oDirect(), 0);
                closeQuietly(plain);
                return new OsHandle(direct, CacheBypassMode.LinuxODirect);
            } catch (ErrnoException e) {
                // EINVAL: file system without direct I/O (tmpfs, some FUSE mounts).
            }
        }
        return new OsHandle(plain, CacheBypassMode.None);
    }

    private static FileDescriptor open(File path, int flags) throws IOException {
        try {
            return Os.open(path.getPath(), flags, MODE);
        } catch (ErrnoException e) {
            throw new IOException(path.getName() + ": " + e.getMessage(), e);
        }
    }

    @Override
    public boolean dropCache(IoHandle handle) {
        try {
            handle.sync();
        } catch (IOException ignored) {
            // Best effort.
        }
        return false;
    }

    @Override
    public IoBuffer allocate(int bytes) {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O_MR1) {
            IoBuffer mapped = Api27.allocate(bytes);
            if (mapped != null) {
                return mapped;
            }
        }
        return new IoBuffer(ByteBuffer.allocateDirect(bytes), false, () -> { });
    }

    @TargetApi(Build.VERSION_CODES.O_MR1)
    @SuppressLint("UseRequiresApi") // @RequiresApi is AndroidX (not used); the only caller checks SDK_INT >= 27
    private static final class Api27 {
        static IoBuffer allocate(int bytes) {
            try {
                final SharedMemory memory = SharedMemory.create("hb-io", bytes);
                final ByteBuffer mapped = memory.mapReadWrite();
                return new IoBuffer(mapped, true, () -> {
                    SharedMemory.unmap(mapped);
                    memory.close();
                });
            } catch (ErrnoException e) {
                return null;
            }
        }
    }

    private static void closeQuietly(FileDescriptor fd) {
        try {
            Os.close(fd);
        } catch (ErrnoException ignored) {
            // Nothing to do.
        }
    }

    private static final class OsHandle extends IoHandle {
        private final FileDescriptor fd;
        private volatile boolean closed;

        OsHandle(FileDescriptor fd, CacheBypassMode mode) {
            super(mode);
            this.fd = fd;
        }

        @Override
        public int read(ByteBuffer buffer, long offset) throws IOException {
            try {
                return Os.pread(fd, buffer, offset);
            } catch (ErrnoException e) {
                throw new IOException("pread at " + offset + ": " + e.getMessage(), e);
            }
        }

        @Override
        public void write(ByteBuffer buffer, long offset) throws IOException {
            try {
                while (buffer.hasRemaining()) {
                    int written = Os.pwrite(fd, buffer, offset);
                    if (written <= 0) {
                        throw new IOException("pwrite at " + offset + " wrote nothing.");
                    }
                    offset += written;
                }
            } catch (ErrnoException e) {
                throw new IOException("pwrite at " + offset + ": " + e.getMessage(), e);
            }
        }

        @Override
        public void sync() throws IOException {
            try {
                Os.fsync(fd);
            } catch (ErrnoException e) {
                throw new IOException("fsync: " + e.getMessage(), e);
            }
        }

        @Override
        public void close() {
            if (!closed) {
                closed = true;
                closeQuietly(fd);
            }
        }
    }
}
