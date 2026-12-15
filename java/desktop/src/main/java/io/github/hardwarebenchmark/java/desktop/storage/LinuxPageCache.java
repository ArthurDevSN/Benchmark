package io.github.hardwarebenchmark.java.desktop.storage;

import java.nio.IntBuffer;
import java.nio.file.Path;
import org.lwjgl.system.JNI;
import org.lwjgl.system.Library;
import org.lwjgl.system.MemoryStack;
import org.lwjgl.system.SharedLibrary;
import org.lwjgl.system.linux.FCNTL;
import org.lwjgl.system.linux.UNISTD;

/**
 * {@code posix_fadvise(POSIX_FADV_DONTNEED)} through LWJGL (the JDK has no call for it): asks Linux to drop the cached
 * pages of a file, so that the next reads come from the device. The advice applies to the file, so a descriptor of
 * its own is opened for the call.
 */
final class LinuxPageCache {
    private static final int POSIX_FADV_DONTNEED = 4;
    private static final Object LOCK = new Object();
    private static long fadvise = -1;

    private LinuxPageCache() {
    }

    static boolean drop(Path path) {
        try {
            long function = function();
            if (function == 0) {
                return false;
            }
            try (MemoryStack stack = MemoryStack.stackPush()) {
                IntBuffer errno = stack.mallocInt(1);
                int fd = FCNTL.open(errno, path.toString(), FCNTL.O_RDONLY | FCNTL.O_CLOEXEC | FCNTL.O_NOFOLLOW, 0);
                if (fd < 0) {
                    return false;
                }
                try {
                    // posix_fadvise(int fd, off_t offset, off_t len, int advice): the descriptor is passed in a full
                    // register (64-bit Linux ABIs read its low 32 bits), offset and length are 64-bit.
                    return JNI.callPJJI(fd, 0L, 0L, POSIX_FADV_DONTNEED, function) == 0;
                } finally {
                    UNISTD.close(errno, fd);
                }
            }
        } catch (RuntimeException | LinkageError e) {
            return false;
        }
    }

    private static long function() {
        synchronized (LOCK) {
            if (fadvise < 0) {
                fadvise = 0;
                // 64-bit only: on 32-bit systems off_t would not match the 64-bit arguments passed above.
                if (System.getProperty("os.arch", "").contains("64")) {
                    try {
                        SharedLibrary libc = Library.loadNative(LinuxPageCache.class, "org.lwjgl", "libc.so.6");
                        long address = libc.getFunctionAddress("posix_fadvise64");
                        fadvise = address != 0 ? address : libc.getFunctionAddress("posix_fadvise");
                    } catch (RuntimeException | LinkageError e) {
                        fadvise = 0;
                    }
                }
            }
            return fadvise;
        }
    }
}
