package io.github.hardwarebenchmark.java.storage;

import io.github.hardwarebenchmark.java.core.Availability;
import io.github.hardwarebenchmark.java.core.CancellationToken;
import io.github.hardwarebenchmark.java.core.DeterministicRandom;
import io.github.hardwarebenchmark.java.core.EngineEnvironment;
import io.github.hardwarebenchmark.java.core.ExecutionProfile;
import io.github.hardwarebenchmark.java.core.KernelValidation;
import java.io.BufferedReader;
import java.io.File;
import java.io.FileReader;
import java.io.IOException;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.util.ArrayList;
import java.util.Collections;
import java.util.List;
import java.util.Locale;
import java.util.UUID;
import java.util.concurrent.atomic.AtomicLong;
import java.util.function.Consumer;

/**
 * State shared by the storage tests of one run (the .NET StorageSession) with the same safety rules: files live in a
 * folder owned by the application and are created exclusively under a random name, free space is checked and a
 * reserve left untouched, the bytes written by the whole run never exceed the write budget, and every file created
 * is deleted on close. Leftovers of an earlier crash are removed at the next run (own folder and naming only).
 */
public final class StorageSession implements AutoCloseable {
    public static final String FILE_PREFIX = "hb-storage-";
    public static final String FILE_EXTENSION = ".tmp";
    public static final String FOLDER_NAME = "StorageTest";
    /** Folder created inside a target chosen by the user (the .NET CustomFolderName). */
    public static final String CUSTOM_FOLDER_NAME = "HardwareBenchmark-StorageTest";
    public static final long MINIMUM_FILE_SIZE_BYTES = 64L << 20;
    public static final long MOBILE_MAX_FILE_SIZE_BYTES = 256L << 20;
    public static final long MOBILE_MAX_WRITE_BUDGET_BYTES = 2L << 30;
    /** Alignment satisfying 512-byte and 4 KiB sector devices (buffers, offsets and lengths with O_DIRECT). */
    public static final int ALIGNMENT = 4096;
    private static final long SIZE_GRANULARITY = 4L << 20;
    private static final long PATTERN_SEED = 0x5707A6E0DA7A0001L;

    /** The shared test file of the session. */
    public static final class DataFile {
        public final File path;
        public final IoHandle handle;
        public final long length;

        DataFile(File path, IoHandle handle, long length) {
            this.path = path;
            this.handle = handle;
            this.length = length;
        }

        public CacheBypassMode mode() {
            return handle.mode;
        }

        public boolean bypassesCache() {
            return handle.bypassesCache();
        }
    }

    public final StorageIo io;
    public final File directory;
    public final boolean customTarget;
    public final boolean mobile;
    public final long fileSizeBytes;
    public final long writeBudgetBytes;
    public final int patternBytes;
    public final String fileSystem;
    public final String driveType;
    public final Long volumeTotalBytes;
    public final Long volumeFreeBytes;
    public final boolean ramBacked;
    public final List<String> warnings;
    private final Availability availability;
    private final boolean requestBypass;
    private final Consumer<String> log;
    private final Object gate = new Object();
    private final Object creationGate = new Object();
    private final List<File> createdFiles = new ArrayList<>();
    private final AtomicLong written = new AtomicLong();
    private IoBuffer pattern;
    private DataFile dataFile;
    private boolean disposed;

    // Test files must fit in the space that is free now (getUsableSpace), as in the .NET engine.
    public StorageSession(ExecutionProfile profile, EngineEnvironment environment, StorageIo io, boolean useDirectIo, Consumer<String> log) {
        this(profile, environment, io, StorageTestOptions.withDirectIo(useDirectIo), log);
    }

    public StorageSession(ExecutionProfile profile, EngineEnvironment environment, StorageIo io, StorageTestOptions options, Consumer<String> log) {
        this.io = io;
        this.log = log != null ? log : message -> { };
        requestBypass = options.useDirectIo;
        mobile = environment.mobile;
        customTarget = options.targetDirectory != null;
        directory = customTarget
                ? new File(new File(options.targetDirectory).getAbsoluteFile(), CUSTOM_FOLDER_NAME)
                : new File(environment.storageDirectory, FOLDER_NAME);
        long requestedSize = options.fileSizeBytes != null ? options.fileSizeBytes : profile.storageFileSizeBytes;
        long budget = profile.storageWriteBudgetBytes;
        if (mobile) {
            requestedSize = Math.min(requestedSize, MOBILE_MAX_FILE_SIZE_BYTES);
            budget = Math.min(budget, MOBILE_MAX_WRITE_BUDGET_BYTES);
        }
        requestedSize = Math.max(MINIMUM_FILE_SIZE_BYTES, requestedSize / SIZE_GRANULARITY * SIZE_GRANULARITY);
        patternBytes = mobile ? 16 << 20 : 64 << 20;
        List<String> notes = new ArrayList<>();

        File probe = nearestExistingDirectory(directory);
        long total = probe != null ? probe.getTotalSpace() : 0;
        //noinspection UsableSpace
        long free = probe != null ? probe.getUsableSpace() : 0;
        if (total > 0) {
            volumeTotalBytes = total;
            volumeFreeBytes = free;
        } else {
            volumeTotalBytes = null;
            volumeFreeBytes = null;
            notes.add("Free space could not be determined.");
        }
        String type = probe != null ? fileSystemType(probe) : null;
        fileSystem = type != null ? type : probe != null ? io.fileSystemType(probe) : null;

        long fileSize = requestedSize;
        Availability available = Availability.SUPPORTED;
        if (volumeFreeBytes != null) {
            long reserve = reserveBytes(volumeTotalBytes);
            long usable = volumeFreeBytes - reserve;
            if (usable < fileSize + (fileSize / 2)) {
                fileSize = Math.max(0, usable / 2 / SIZE_GRANULARITY * SIZE_GRANULARITY);
                if (fileSize >= MINIMUM_FILE_SIZE_BYTES) {
                    notes.add("Test file reduced to " + (fileSize >> 20) + " MiB because of limited free space.");
                }
            }
            if (fileSize < MINIMUM_FILE_SIZE_BYTES) {
                available = Availability.unsupported("Not enough free space: " + (volumeFreeBytes >> 20) + " MiB free, at least "
                        + (((MINIMUM_FILE_SIZE_BYTES * 3 / 2) + reserve) >> 20) + " MiB needed (including a " + (reserve >> 20)
                        + " MiB reserve that is never used).");
            }
        }
        String kind = fileSystem != null ? fileSystem.toLowerCase(Locale.ROOT) : "";
        boolean uncPath = directory.getPath().startsWith("\\\\");
        if (kind.equals("tmpfs") || kind.equals("ramfs")) {
            notes.add("The target is a RAM-backed file system: results do not measure a storage device and are not scored.");
            ramBacked = true;
            driveType = "Ram";
        } else if (uncPath || kind.startsWith("nfs") || kind.equals("cifs") || kind.startsWith("smb") || kind.equals("sshfs") || kind.equals("9p")
                || kind.equals("afpfs") || kind.equals("webdav")) {
            notes.add("The target is a network file system: results include network latency and bandwidth.");
            ramBacked = false;
            driveType = "Network";
        } else {
            ramBacked = false;
            driveType = fileSystem != null ? "Fixed" : null;
        }
        if (options.useDirectIo && !io.supportsBypass()) {
            notes.add(io.bypassUnavailableReason());
        }
        availability = available;
        fileSizeBytes = fileSize;
        writeBudgetBytes = Math.max(budget, fileSize);
        warnings = Collections.unmodifiableList(notes);
    }

    public Availability availability() {
        return availability;
    }

    public long bytesWritten() {
        return written.get();
    }

    /** Incompressible pseudo-random data (file content at offset o is pattern[o mod patternBytes]). Allocated on first use. */
    public IoBuffer pattern() {
        synchronized (gate) {
            if (disposed) {
                throw new IllegalStateException("The storage session is closed.");
            }
            if (pattern == null) {
                IoBuffer buffer = io.allocate(patternBytes);
                DeterministicRandom random = new DeterministicRandom(PATTERN_SEED);
                byte[] chunk = new byte[1 << 20];
                ByteBuffer target = buffer.buffer.duplicate();
                IoBuffer.window(target, 0, patternBytes);
                for (int offset = 0; offset < patternBytes; offset += chunk.length) {
                    random.fill(chunk, 0, chunk.length);
                    target.put(chunk);
                }
                pattern = buffer;
            }
            return pattern;
        }
    }

    /** Remaining usable bytes of the write budget, reserved for one operation set. */
    public long claimBudget(long requested) {
        while (true) {
            long current = written.get();
            long grant = Math.min(requested, writeBudgetBytes - current);
            if (grant <= 0) {
                return 0;
            }
            if (written.compareAndSet(current, current + grant)) {
                return grant;
            }
        }
    }

    /** Returns the unused part of a claim. */
    public void releaseBudget(long unused) {
        if (unused > 0) {
            written.addAndGet(-unused);
        }
    }

    /** The shared data file (created and filled with the pattern on first use; the fill counts against the budget). */
    public DataFile dataFile(CancellationToken token) throws IOException {
        synchronized (creationGate) {
            synchronized (gate) {
                if (disposed) {
                    throw new IllegalStateException("The storage session is closed.");
                }
                if (dataFile != null) {
                    return dataFile;
                }
            }
            return createDataFile(token);
        }
    }

    private DataFile createDataFile(CancellationToken token) throws IOException {
        File path = newFilePath(null);
        IoHandle handle = io.createNew(path, requestBypass && io.supportsBypass());
        try {
            long grant = claimBudget(fileSizeBytes);
            if (grant < fileSizeBytes) {
                releaseBudget(grant);
                throw new IllegalStateException("The storage write budget is smaller than the test file.");
            }
            fillSequential(handle, fileSizeBytes, token);
            if (!handle.bypassesCache()) {
                io.dropCache(handle);
            }
            DataFile file = new DataFile(path, handle, fileSizeBytes);
            synchronized (gate) {
                dataFile = file;
            }
            log.accept("Storage test file created (" + (fileSizeBytes >> 20) + " MiB, cache bypass: " + handle.mode.describe() + ").");
            return file;
        } catch (IOException | RuntimeException | Error e) {
            handle.close();
            deleteFile(path);
            throw e;
        }
    }

    private void fillSequential(IoHandle handle, long length, CancellationToken token) throws IOException {
        final int block = 4 << 20;
        ByteBuffer source = pattern().buffer.duplicate().order(ByteOrder.LITTLE_ENDIAN);
        for (long offset = 0; offset < length; offset += block) {
            token.throwIfCancellationRequested();
            int size = (int) Math.min(block, length - offset);
            handle.write(IoBuffer.window(source, (int) (offset % patternBytes), size), offset);
        }
    }

    /** A new unique path in the application folder, tracked for deletion. */
    public File newFilePath(String suffix) {
        synchronized (gate) {
            if (disposed) {
                throw new IllegalStateException("The storage session is closed.");
            }
            if (createdFiles.isEmpty()) {
                //noinspection ResultOfMethodCallIgnored
                directory.mkdirs();
                removeStaleFiles();
            }
            File path = new File(directory, FILE_PREFIX + UUID.randomUUID().toString().replace("-", "") + (suffix != null ? suffix : "") + FILE_EXTENSION);
            createdFiles.add(path);
            return path;
        }
    }

    /** Deletes a file created by this session. */
    public void deleteFile(File path) {
        synchronized (gate) {
            if (!createdFiles.remove(path)) {
                throw new IllegalStateException("Only files created by this session can be deleted.");
            }
        }
        tryDelete(path);
    }

    /** Reads sample blocks of the data file and compares them with the pattern (untimed validation). */
    public KernelValidation verifyDataFile(DataFile file, int samples, int blockSize, long seed) throws IOException {
        try (IoBuffer buffer = io.allocate(blockSize)) {
            ByteBuffer expected = pattern().buffer.duplicate().order(ByteOrder.LITTLE_ENDIAN);
            DeterministicRandom random = new DeterministicRandom(seed);
            long blocks = file.length / blockSize;
            for (int i = 0; i < samples; i++) {
                long offset = random.nextInt((int) Math.min(Integer.MAX_VALUE, blocks)) * (long) blockSize;
                int read = file.handle.read(IoBuffer.window(buffer.buffer, 0, blockSize), offset);
                IoBuffer.window(buffer.buffer, 0, blockSize);
                if (read != blockSize || !buffer.buffer.equals(IoBuffer.window(expected, (int) (offset % patternBytes), blockSize))) {
                    return KernelValidation.failed("Data read back at offset " + offset + " does not match what was written.");
                }
            }
            return KernelValidation.PASSED;
        }
    }

    @Override
    public void close() {
        List<File> files;
        synchronized (gate) {
            if (disposed) {
                return;
            }
            disposed = true;
            if (dataFile != null) {
                try {
                    dataFile.handle.close();
                } catch (IOException ignored) {
                    // Deleted below anyway.
                }
                dataFile = null;
            }
            if (pattern != null) {
                pattern.close();
                pattern = null;
            }
            files = new ArrayList<>(createdFiles);
            createdFiles.clear();
        }
        for (File path : files) {
            tryDelete(path);
        }
        String[] left = directory.list();
        if (left != null && left.length == 0) {
            //noinspection ResultOfMethodCallIgnored
            directory.delete();
        }
    }

    /** Space that storage tests never use: max(512 MiB, 5 % of the volume capped at 10 GiB). */
    public static long reserveBytes(long volumeTotal) {
        return Math.max(512L << 20, Math.min(10L << 30, volumeTotal / 20));
    }

    /** Removes files left by an interrupted earlier run (own folder, own naming pattern, older than 10 minutes). */
    private void removeStaleFiles() {
        File[] files = directory.listFiles();
        if (files == null) {
            return;
        }
        long now = System.currentTimeMillis();
        for (File file : files) {
            String name = file.getName();
            if (file.isFile() && name.startsWith(FILE_PREFIX) && name.endsWith(FILE_EXTENSION) && now - file.lastModified() >= 10 * 60_000L
                    && file.delete()) {
                log.accept("Removed a leftover storage test file: " + name);
            }
        }
    }

    private void tryDelete(File path) {
        if (path.exists() && !path.delete()) {
            log.accept("Could not delete " + path.getName() + ".");
        }
    }

    private static File nearestExistingDirectory(File path) {
        File current = path.getAbsoluteFile();
        while (current != null && !current.exists()) {
            current = current.getParentFile();
        }
        return current;
    }

    /** File system type of the mount holding {@code path}, from /proc/self/mounts (longest mount point prefix). */
    static String fileSystemType(File path) {
        String target;
        try {
            target = path.getCanonicalPath();
        } catch (IOException e) {
            target = path.getAbsolutePath();
        }
        String best = null;
        int bestLength = -1;
        try (BufferedReader reader = new BufferedReader(new FileReader("/proc/self/mounts"))) {
            String line;
            while ((line = reader.readLine()) != null) {
                String[] parts = line.split(" ");
                if (parts.length < 3) {
                    continue;
                }
                String mountPoint = parts[1].replace("\\040", " ");
                boolean matches = target.equals(mountPoint) || mountPoint.equals("/")
                        || target.startsWith(mountPoint.endsWith("/") ? mountPoint : mountPoint + "/");
                if (matches && mountPoint.length() > bestLength) {
                    best = parts[2];
                    bestLength = mountPoint.length();
                }
            }
        } catch (IOException | RuntimeException e) {
            return null;
        }
        return best;
    }
}
