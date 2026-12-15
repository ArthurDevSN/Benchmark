package io.github.hardwarebenchmark.java.ios;

import android.system.ErrnoException;
import android.system.Os;
import android.system.OsConstants;

import io.github.hardwarebenchmark.java.storage.CacheBypassMode;
import io.github.hardwarebenchmark.java.storage.IoBuffer;
import io.github.hardwarebenchmark.java.storage.IoHandle;
import io.github.hardwarebenchmark.java.storage.StorageIo;

import org.robovm.rt.VM;

import java.io.File;
import java.io.FileDescriptor;
import java.io.IOException;
import java.nio.ByteBuffer;

/**
 * File I/O through RoboVM's libcore (android.system.Os over the iOS C library; its OsConstants are functions that
 * return the values of the system it runs on): positional pread / pwrite on a file descriptor, with the cache turned
 * off by fcntl(F_NOCACHE) as the .NET engine does on Apple systems, and page-aligned buffers outside the Java heap.
 * iOS offers no way to drop cached pages, as macOS.
 */
final class IosStorageIo implements StorageIo {
    /** fcntl command of sys/fcntl.h: no data caching for this file descriptor (macOS and iOS). */
    private static final int F_NOCACHE = 48;
    private static final int MODE = OsConstants.S_IRUSR() | OsConstants.S_IWUSR();

    private final int pageSize;

    IosStorageIo(long pageSize) {
        this.pageSize = pageSize > 0 && pageSize <= 1 << 20 ? (int) pageSize : 16384;
    }

    @Override
    public boolean supportsBypass() {
        return true;
    }

    @Override
    public IoHandle createNew(File path, boolean bypass) throws IOException {
        return withBypass(open(path, OsConstants.O_RDWR() | OsConstants.O_CREAT() | OsConstants.O_EXCL()), bypass);
    }

    @Override
    public IoHandle createNewSynchronous(File path) throws IOException {
        return new OsHandle(open(path, OsConstants.O_WRONLY() | OsConstants.O_CREAT() | OsConstants.O_EXCL() | OsConstants.O_SYNC()), CacheBypassMode.None);
    }

    @Override
    public IoHandle open(File path, boolean write, boolean bypass) throws IOException {
        return withBypass(open(path, write ? OsConstants.O_RDWR() : OsConstants.O_RDONLY()), bypass);
    }

    /** F_NOCACHE on the open descriptor; a file system that refuses it keeps the OS cache, and the tests say so. */
    private static IoHandle withBypass(FileDescriptor fd, boolean bypass) {
        if (bypass) {
            try {
                if (Os.fcntlInt(fd, F_NOCACHE, 1) == 0) {
                    return new OsHandle(fd, CacheBypassMode.AppleNoCache);
                }
            } catch (ErrnoException e) {
                // The OS cache is used.
            }
        }
        return new OsHandle(fd, CacheBypassMode.None);
    }

    private static FileDescriptor open(File path, int flags) throws IOException {
        try {
            return Os.open(path.getPath(), flags, MODE);
        } catch (ErrnoException e) {
            throw new IOException(path.getName() + ": " + e.getMessage(), e);
        }
    }

    /** Flushes the file; iOS, as macOS, cannot drop its cached pages (F_NOCACHE files are not cached). */
    @Override
    public boolean dropCache(IoHandle handle) {
        try {
            handle.sync();
        } catch (IOException ignored) {
            // Best effort.
        }
        return false;
    }

    /** A page-aligned buffer from malloc, freed as soon as the test closes it. */
    @Override
    public IoBuffer allocate(int bytes) {
        long size = (long) bytes + pageSize;
        if (size <= Integer.MAX_VALUE) {
            try {
                long address = VM.malloc((int) size);
                if (address != 0) {
                    long aligned = (address + pageSize - 1) & -(long) pageSize;
                    ByteBuffer buffer = VM.newDirectByteBuffer(aligned, bytes);
                    return new IoBuffer(buffer, true, () -> VM.free(address));
                }
            } catch (OutOfMemoryError ignored) {
                // Falls back to a Java direct buffer.
            }
        }
        return new IoBuffer(ByteBuffer.allocateDirect(bytes), false, () -> { });
    }

    @Override
    public String fileSystemType(File path) {
        File existing = Darwin.existing(path);
        Darwin.Volume volume = existing != null ? Darwin.volume(existing.getPath()) : null;
        return volume != null ? volume.fileSystem : null;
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
