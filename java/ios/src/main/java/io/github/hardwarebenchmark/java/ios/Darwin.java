package io.github.hardwarebenchmark.java.ios;

import org.robovm.rt.bro.Bro;
import org.robovm.rt.bro.Struct;
import org.robovm.rt.bro.annotation.Bridge;
import org.robovm.rt.bro.annotation.Library;
import org.robovm.rt.bro.annotation.MachineSizedUInt;
import org.robovm.rt.bro.ptr.BytePtr;
import org.robovm.rt.bro.ptr.LongPtr;
import org.robovm.rt.bro.ptr.MachineSizedUIntPtr;
import org.robovm.rt.bro.ptr.VoidPtr;

import java.nio.ByteBuffer;
import java.nio.ByteOrder;

/**
 * libSystem functions that the iOS bindings do not wrap, as the .NET IosNative: sysctl by name (core counts, caches,
 * model identifier), the memory this app may still use, and statfs (the volume that holds a path).
 */
@Library("System")
final class Darwin {
    /**
     * struct statfs of arm64 (64-bit inodes, the only layout on iOS devices and Apple-silicon simulators): f_bsize at
     * 0, f_blocks at 8, f_bavail at 24, f_fstypename at 72 (16 bytes), f_mntonname at 88 (1024 bytes); 2168 in all.
     */
    private static final int STATFS_SIZE = 2168;
    private static final int STATFS_TYPE_NAME = 72;
    private static final int STATFS_MOUNT_NAME = 88;
    private static final int TYPE_NAME_LENGTH = 16;
    private static final int PATH_LENGTH = 1024;

    static {
        Bro.bind(Darwin.class);
    }

    private Darwin() {
    }

    @Bridge(symbol = "sysctlbyname")
    private static native int sysctlBytes(BytePtr name, BytePtr value, MachineSizedUIntPtr length, VoidPtr newValue,
            @MachineSizedUInt long newLength);

    @Bridge(symbol = "sysctlbyname")
    private static native int sysctlInteger(BytePtr name, LongPtr value, MachineSizedUIntPtr length, VoidPtr newValue,
            @MachineSizedUInt long newLength);

    /** Memory this app can still allocate before iOS terminates it (iOS 13+); 0 where it does not apply (simulator). */
    @Bridge(symbol = "os_proc_available_memory")
    private static native @MachineSizedUInt long procAvailableMemory();

    @Bridge(symbol = "statfs")
    private static native int statfsNative(BytePtr path, BytePtr buffer);

    /** A text sysctl ("hw.machine", "kern.osrelease"), or null. */
    static String sysctlString(String name) {
        BytePtr key = BytePtr.toBytePtrAsciiZ(name);
        MachineSizedUIntPtr length = new MachineSizedUIntPtr();
        length.set(0);
        if (sysctlBytes(key, null, length, null, 0) != 0) {
            return null;
        }
        long size = length.get();
        if (size <= 0 || size > 1 << 16) {
            return null;
        }
        BytePtr buffer = Struct.allocate(BytePtr.class, (int) size);
        if (sysctlBytes(key, buffer, length, null, 0) != 0) {
            return null;
        }
        byte[] bytes = buffer.toByteArray((int) Math.min(size, length.get()));
        String text = cString(bytes, 0, bytes.length).trim();
        return text.isEmpty() ? null : text;
    }

    /** An integer sysctl of 4 or 8 bytes (a 4-byte value is sign-extended, as the .NET reader does), or null. */
    static Long sysctlLong(String name) {
        LongPtr value = new LongPtr(0);
        MachineSizedUIntPtr length = new MachineSizedUIntPtr();
        length.set(8);
        if (sysctlInteger(BytePtr.toBytePtrAsciiZ(name), value, length, null, 0) != 0) {
            return null;
        }
        long size = length.get();
        if (size == 4) {
            // Little-endian: the value is in the low half of the zeroed 8 bytes.
            return (long) (int) value.get();
        }
        return size == 8 ? value.get() : null;
    }

    static Integer sysctlInt(String name) {
        Long value = sysctlLong(name);
        return value != null && value >= 0 && value <= Integer.MAX_VALUE ? (int) (long) value : null;
    }

    /** os_proc_available_memory, or 0 when unknown. */
    static long availableMemory() {
        try {
            return procAvailableMemory();
        } catch (LinkageError e) {
            return 0;
        }
    }

    /** The volume that holds {@code path}: mount point, type ("apfs"), size and free bytes; null when unknown. */
    static Volume volume(String path) {
        if (!IosTarget.ARM64) {
            return null;
        }
        BytePtr buffer = Struct.allocate(BytePtr.class, STATFS_SIZE);
        if (statfsNative(BytePtr.toBytePtrZ(path), buffer) != 0) {
            return null;
        }
        byte[] bytes = buffer.toByteArray(STATFS_SIZE);
        ByteBuffer raw = ByteBuffer.wrap(bytes).order(ByteOrder.LITTLE_ENDIAN);
        long blockSize = raw.getInt(0) & 0xFFFFFFFFL;
        long blocks = raw.getLong(8);
        long available = raw.getLong(24);
        String type = cString(bytes, STATFS_TYPE_NAME, TYPE_NAME_LENGTH);
        String mount = cString(bytes, STATFS_MOUNT_NAME, PATH_LENGTH);
        return new Volume(mount.isEmpty() ? null : mount, type.isEmpty() ? null : type, blocks * blockSize, available * blockSize);
    }

    /** The path itself or its nearest folder that exists (a test folder is created only when the tests run). */
    static java.io.File existing(java.io.File path) {
        java.io.File current = path.getAbsoluteFile();
        while (current != null && !current.exists()) {
            current = current.getParentFile();
        }
        return current;
    }

    private static String cString(byte[] bytes, int offset, int maximum) {
        int end = offset;
        int limit = Math.min(bytes.length, offset + maximum);
        while (end < limit && bytes[end] != 0) {
            end++;
        }
        return new String(bytes, offset, end - offset, java.nio.charset.StandardCharsets.UTF_8);
    }

    /** statfs of a volume. */
    static final class Volume {
        final String mountPoint;
        final String fileSystem;
        final long totalBytes;
        final long freeBytes;

        Volume(String mountPoint, String fileSystem, long totalBytes, long freeBytes) {
            this.mountPoint = mountPoint;
            this.fileSystem = fileSystem;
            this.totalBytes = totalBytes;
            this.freeBytes = freeBytes;
        }
    }
}
