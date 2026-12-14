package io.github.hardwarebenchmark.java.storage;

import java.io.File;
import java.io.IOException;
import java.nio.ByteBuffer;
import java.nio.channels.FileChannel;
import java.nio.file.OpenOption;
import java.nio.file.StandardOpenOption;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.List;

/** Storage I/O on the desktop JVM for unit tests: FileChannel positional I/O, no cache bypass. */
public final class JvmStorageIo implements StorageIo {
    @Override
    public IoHandle createNew(File path, boolean bypass) throws IOException {
        return open(path, StandardOpenOption.CREATE_NEW, StandardOpenOption.READ, StandardOpenOption.WRITE);
    }

    @Override
    public IoHandle createNewSynchronous(File path) throws IOException {
        return open(path, StandardOpenOption.CREATE_NEW, StandardOpenOption.WRITE, StandardOpenOption.SYNC);
    }

    @Override
    public IoHandle open(File path, boolean write, boolean bypass) throws IOException {
        List<OpenOption> options = new ArrayList<>(Arrays.<OpenOption>asList(StandardOpenOption.READ));
        if (write) {
            options.add(StandardOpenOption.WRITE);
        }
        return open(path, options.toArray(new OpenOption[0]));
    }

    private static IoHandle open(File path, OpenOption... options) throws IOException {
        final FileChannel channel = FileChannel.open(path.toPath(), options);
        return new IoHandle(CacheBypassMode.None) {
            @Override
            public int read(ByteBuffer buffer, long offset) throws IOException {
                return Math.max(0, channel.read(buffer, offset));
            }

            @Override
            public void write(ByteBuffer buffer, long offset) throws IOException {
                while (buffer.hasRemaining()) {
                    offset += channel.write(buffer, offset);
                }
            }

            @Override
            public void sync() throws IOException {
                channel.force(true);
            }

            @Override
            public void close() throws IOException {
                channel.close();
            }
        };
    }

    @Override
    public boolean dropCache(IoHandle handle) {
        return false;
    }

    @Override
    public IoBuffer allocate(int bytes) {
        return new IoBuffer(ByteBuffer.allocateDirect(bytes), false, () -> { });
    }

    @Override
    public boolean supportsBypass() {
        return false;
    }
}
