package io.github.hardwarebenchmark.java.desktop.storage;

import io.github.hardwarebenchmark.java.desktop.platform.HostOs;
import io.github.hardwarebenchmark.java.storage.CacheBypassMode;
import io.github.hardwarebenchmark.java.storage.IoBuffer;
import io.github.hardwarebenchmark.java.storage.IoHandle;
import io.github.hardwarebenchmark.java.storage.StorageIo;
import io.github.hardwarebenchmark.java.storage.StorageSession;
import java.io.File;
import java.io.IOException;
import java.nio.ByteBuffer;
import java.nio.channels.ClosedChannelException;
import java.nio.channels.FileChannel;
import java.nio.file.FileAlreadyExistsException;
import java.nio.file.Files;
import java.nio.file.LinkOption;
import java.nio.file.NoSuchFileException;
import java.nio.file.OpenOption;
import java.nio.file.Path;
import java.nio.file.StandardOpenOption;
import java.util.ArrayList;
import java.util.Collections;
import java.util.HashMap;
import java.util.HashSet;
import java.util.Iterator;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.concurrent.ConcurrentHashMap;

/**
 * File I/O for the desktop through {@link FileChannel}. Cache bypass uses the JDK's
 * {@code com.sun.nio.file.ExtendedOpenOption.DIRECT}, which is what the .NET engine does by hand: {@code O_DIRECT} set with
 * {@code fcntl} after the file is opened on Linux, {@code F_NOCACHE} on macOS and {@code FILE_FLAG_NO_BUFFERING} on
 * Windows. When the file system refuses it, the file is used through the OS cache and the tests say so.
 *
 * <p>A FileChannel serializes positional I/O on Windows and takes a lock per operation everywhere, so a handle gives
 * every thread its own channel on the same file (the .NET engine reads one handle with pread from all threads). The
 * channel of a thread that has ended is handed to the next thread, so a handle holds at most one channel per thread
 * running at the same time.
 */
public final class DesktopStorageIo implements StorageIo {
    private static final int ALIGNMENT = StorageSession.ALIGNMENT;
    /** The JDK's direct I/O option (module jdk.unsupported, looked up at run time), or null on a runtime without it. */
    static final OpenOption DIRECT = loadDirectOption();

    private final HostOs os;
    /** Directories whose file system refused cache bypass: not tried again (each refusal costs the JDK a descriptor). */
    private final Set<Path> refused = ConcurrentHashMap.newKeySet();

    public DesktopStorageIo(HostOs os) {
        this.os = os;
    }

    /** The bypass this operating system offers through the JDK's direct I/O option. */
    public CacheBypassMode bypassMode() {
        switch (os) {
            case WINDOWS:
                return CacheBypassMode.WindowsNoBuffering;
            case MACOS:
                return CacheBypassMode.AppleNoCache;
            default:
                return CacheBypassMode.LinuxODirect;
        }
    }

    @Override
    public boolean supportsBypass() {
        return DIRECT != null;
    }

    @Override
    public String bypassUnavailableReason() {
        return "This Java runtime has no direct I/O (module jdk.unsupported): the OS cache is in use.";
    }

    static OpenOption loadDirectOption() {
        try {
            Class<?> type = Class.forName("com.sun.nio.file.ExtendedOpenOption");
            Object[] constants = type.getEnumConstants();
            if (constants != null) {
                for (Object constant : constants) {
                    if (constant instanceof OpenOption && "DIRECT".equals(((Enum<?>) constant).name())) {
                        return (OpenOption) constant;
                    }
                }
            }
        } catch (ClassNotFoundException | LinkageError ignored) {
            // A runtime image without jdk.unsupported: the files are used through the OS cache.
        }
        return null;
    }

    @Override
    public IoHandle createNew(File file, boolean bypass) throws IOException {
        Path path = file.toPath().toAbsolutePath();
        Set<OpenOption> reopen = options(StandardOpenOption.READ, StandardOpenOption.WRITE, LinkOption.NOFOLLOW_LINKS);
        if (bypass && DIRECT != null && bypassAllowed(path)) {
            try {
                FileChannel channel = FileChannel.open(path, with(reopen, StandardOpenOption.CREATE_NEW, DIRECT));
                if (alignmentSupported(path)) {
                    return new ChannelHandle(path, channel, bypassMode(), with(reopen, DIRECT));
                }
                channel.close();
                refuse(path);
                return new ChannelHandle(path, FileChannel.open(path, reopen), CacheBypassMode.None, reopen);
            } catch (FileAlreadyExistsException e) {
                throw e;
            } catch (UnsupportedOperationException | IOException e) {
                refuse(path);
                if (Files.exists(path, LinkOption.NOFOLLOW_LINKS)) {
                    // The refused attempt created the file (Unix opens it before setting the flag): use it as it is.
                    return new ChannelHandle(path, FileChannel.open(path, with(reopen, StandardOpenOption.TRUNCATE_EXISTING)),
                            CacheBypassMode.None, reopen);
                }
            }
        }
        return new ChannelHandle(path, FileChannel.open(path, with(reopen, StandardOpenOption.CREATE_NEW)), CacheBypassMode.None, reopen);
    }

    @Override
    public IoHandle createNewSynchronous(File file) throws IOException {
        Path path = file.toPath().toAbsolutePath();
        Set<OpenOption> reopen = options(StandardOpenOption.WRITE, StandardOpenOption.SYNC, LinkOption.NOFOLLOW_LINKS);
        return new ChannelHandle(path, FileChannel.open(path, with(reopen, StandardOpenOption.CREATE_NEW)), CacheBypassMode.None, reopen);
    }

    @Override
    public IoHandle open(File file, boolean write, boolean bypass) throws IOException {
        Path path = file.toPath().toAbsolutePath();
        Set<OpenOption> plain = write
                ? options(StandardOpenOption.READ, StandardOpenOption.WRITE, LinkOption.NOFOLLOW_LINKS)
                : options(StandardOpenOption.READ, LinkOption.NOFOLLOW_LINKS);
        if (bypass && DIRECT != null && bypassAllowed(path)) {
            Set<OpenOption> direct = with(plain, DIRECT);
            try {
                FileChannel channel = FileChannel.open(path, direct);
                if (alignmentSupported(path)) {
                    return new ChannelHandle(path, channel, bypassMode(), direct);
                }
                channel.close();
                refuse(path);
            } catch (NoSuchFileException e) {
                throw e;
            } catch (UnsupportedOperationException | IOException e) {
                refuse(path);
            }
        }
        return new ChannelHandle(path, FileChannel.open(path, plain), CacheBypassMode.None, plain);
    }

    /** Flushes the file, then on Linux drops its cached pages with posix_fadvise (as the .NET engine does). */
    @Override
    public boolean dropCache(IoHandle handle) {
        try {
            handle.sync();
        } catch (IOException ignored) {
            // Best effort: dirty pages are simply not dropped.
        }
        if (os != HostOs.LINUX || !(handle instanceof ChannelHandle)) {
            return false;
        }
        return LinuxPageCache.drop(((ChannelHandle) handle).path);
    }

    @Override
    public IoBuffer allocate(int bytes) {
        return AlignedMemory.allocate(bytes, ALIGNMENT);
    }

    /** "NTFS", "apfs", "ext4"... as the JDK reads it (GetVolumeInformation, statfs or the mount table). */
    @Override
    public String fileSystemType(File path) {
        try {
            String type = Files.getFileStore(path.toPath()).type();
            return type == null || type.isEmpty() ? null : type;
        } catch (IOException | RuntimeException e) {
            return null;
        }
    }

    private boolean bypassAllowed(Path file) {
        Path directory = file.getParent();
        return directory == null || !refused.contains(directory);
    }

    private void refuse(Path file) {
        Path directory = file.getParent();
        if (directory != null) {
            refused.add(directory);
        }
    }

    /**
     * Direct I/O must use multiples of the file system block size: the tests use 4 KiB units, which suits 512-byte
     * and 4 KiB blocks (a larger block size, rare, means the cache is used instead).
     */
    private static boolean alignmentSupported(Path path) {
        try {
            long block = Files.getFileStore(path).getBlockSize();
            return block > 0 && block <= ALIGNMENT && ALIGNMENT % block == 0;
        } catch (IOException | UnsupportedOperationException e) {
            return true; // Unknown: the JDK checks every operation and reports a mismatch as an I/O error.
        }
    }

    private static Set<OpenOption> options(OpenOption... values) {
        Set<OpenOption> set = new HashSet<>();
        Collections.addAll(set, values);
        return Collections.unmodifiableSet(set);
    }

    private static Set<OpenOption> with(Set<OpenOption> base, OpenOption... extra) {
        Set<OpenOption> set = new HashSet<>(base);
        Collections.addAll(set, extra);
        return Collections.unmodifiableSet(set);
    }

    /** One open file: a channel per thread that uses it, all on the same file and with the same options. */
    static final class ChannelHandle extends IoHandle {
        final Path path;
        private final Set<OpenOption> reopenOptions;
        private final List<FileChannel> channels = new ArrayList<>();
        private final Map<Thread, FileChannel> owners = new HashMap<>();
        private final ThreadLocal<FileChannel> local = new ThreadLocal<>();
        private volatile boolean closed;

        ChannelHandle(Path path, FileChannel first, CacheBypassMode mode, Set<OpenOption> reopenOptions) {
            super(mode);
            this.path = path;
            this.reopenOptions = reopenOptions;
            channels.add(first);
            owners.put(Thread.currentThread(), first);
            local.set(first);
        }

        /** Number of channels opened so far (tests). */
        synchronized int channelCount() {
            return channels.size();
        }

        private FileChannel channel() throws IOException {
            FileChannel channel = local.get();
            if (channel != null) {
                return channel;
            }
            synchronized (this) {
                if (closed) {
                    throw new ClosedChannelException();
                }
                for (Iterator<Map.Entry<Thread, FileChannel>> it = owners.entrySet().iterator(); it.hasNext(); ) {
                    Map.Entry<Thread, FileChannel> entry = it.next();
                    if (!entry.getKey().isAlive()) {
                        channel = entry.getValue();
                        it.remove();
                        break;
                    }
                }
                if (channel == null) {
                    channel = FileChannel.open(path, reopenOptions);
                    channels.add(channel);
                }
                owners.put(Thread.currentThread(), channel);
            }
            local.set(channel);
            return channel;
        }

        @Override
        public int read(ByteBuffer buffer, long offset) throws IOException {
            int read = channel().read(buffer, offset);
            return Math.max(read, 0);
        }

        @Override
        public void write(ByteBuffer buffer, long offset) throws IOException {
            FileChannel channel = channel();
            while (buffer.hasRemaining()) {
                int written = channel.write(buffer, offset);
                if (written <= 0) {
                    throw new IOException("Write at " + offset + " wrote nothing.");
                }
                offset += written;
            }
        }

        @Override
        public void sync() throws IOException {
            channel().force(true);
        }

        @Override
        public void close() throws IOException {
            List<FileChannel> open;
            synchronized (this) {
                if (closed) {
                    return;
                }
                closed = true;
                open = new ArrayList<>(channels);
                channels.clear();
                owners.clear();
            }
            local.remove();
            IOException failure = null;
            for (FileChannel channel : open) {
                try {
                    channel.close();
                } catch (IOException e) {
                    failure = e;
                }
            }
            if (failure != null) {
                throw failure;
            }
        }
    }
}
