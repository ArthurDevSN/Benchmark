package io.github.hardwarebenchmark.java.gpu;


import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.nio.IntBuffer;
import java.security.MessageDigest;
import java.security.NoSuchAlgorithmException;

/**
 * Application-owned framebuffer: RGBA8 color texture plus an optional 24-bit depth buffer. Frames are never shown, so
 * the measured time contains rendering only (no presentation, no VSync, no compositor).
 */
final class RenderTarget implements AutoCloseable {
    final int width;
    final int height;
    final int framebuffer;
    final int colorTexture;
    final int depthBuffer;
    private HostBuffer readBack;

    private RenderTarget(int width, int height, int framebuffer, int colorTexture, int depthBuffer) {
        this.width = width;
        this.height = height;
        this.framebuffer = framebuffer;
        this.colorTexture = colorTexture;
        this.depthBuffer = depthBuffer;
    }

    static RenderTarget create(GpuDevice device, int width, int height, boolean depth) {
        int max = Math.min(device.info.maxTextureSize, device.info.maxRenderbufferSize);
        if (width > max || height > max) {
            throw new GpuWorkloadException(width + "×" + height + " exceeds the largest render target of this driver (" + max + " pixels).");
        }

        int[] name = new int[1];
        Gl.glGenTextures(1, name, 0);
        int color = name[0];
        Gl.glBindTexture(Gl.GL_TEXTURE_2D, color);
        Gl.glTexImage2D(Gl.GL_TEXTURE_2D, 0, Gl.GL_RGBA8, width, height, 0, Gl.GL_RGBA, Gl.GL_UNSIGNED_BYTE, null);
        Gl.glTexParameteri(Gl.GL_TEXTURE_2D, Gl.GL_TEXTURE_MIN_FILTER, Gl.GL_LINEAR);
        Gl.glTexParameteri(Gl.GL_TEXTURE_2D, Gl.GL_TEXTURE_MAG_FILTER, Gl.GL_LINEAR);
        Gl.glTexParameteri(Gl.GL_TEXTURE_2D, Gl.GL_TEXTURE_WRAP_S, Gl.GL_CLAMP_TO_EDGE);
        Gl.glTexParameteri(Gl.GL_TEXTURE_2D, Gl.GL_TEXTURE_WRAP_T, Gl.GL_CLAMP_TO_EDGE);
        Gl.glBindTexture(Gl.GL_TEXTURE_2D, 0);

        int depthBuffer = 0;
        if (depth) {
            Gl.glGenRenderbuffers(1, name, 0);
            depthBuffer = name[0];
            Gl.glBindRenderbuffer(Gl.GL_RENDERBUFFER, depthBuffer);
            Gl.glRenderbufferStorage(Gl.GL_RENDERBUFFER, Gl.GL_DEPTH_COMPONENT24, width, height);
            Gl.glBindRenderbuffer(Gl.GL_RENDERBUFFER, 0);
        }

        Gl.glGenFramebuffers(1, name, 0);
        int framebuffer = name[0];
        Gl.glBindFramebuffer(Gl.GL_FRAMEBUFFER, framebuffer);
        Gl.glFramebufferTexture2D(Gl.GL_FRAMEBUFFER, Gl.GL_COLOR_ATTACHMENT0, Gl.GL_TEXTURE_2D, color, 0);
        if (depth) {
            Gl.glFramebufferRenderbuffer(Gl.GL_FRAMEBUFFER, Gl.GL_DEPTH_ATTACHMENT, Gl.GL_RENDERBUFFER, depthBuffer);
        }

        RenderTarget target = new RenderTarget(width, height, framebuffer, color, depthBuffer);
        try {
            device.checkError("Allocating a " + width + "×" + height + " render target");
            int status = Gl.glCheckFramebufferStatus(Gl.GL_FRAMEBUFFER);
            if (status != Gl.GL_FRAMEBUFFER_COMPLETE) {
                throw new GpuWorkloadException("The " + width + "×" + height + " render target is incomplete (" + GlNames.of(status) + ").");
            }
        } catch (RuntimeException e) {
            target.close();
            throw e;
        }
        return target;
    }

    void bind() {
        Gl.glBindFramebuffer(Gl.GL_FRAMEBUFFER, framebuffer);
        Gl.glViewport(0, 0, width, height);
    }

    /** Reads the frame back (after the GPU finished it) and hashes it. Never part of a measured interval. */
    FrameCapture capture() {
        long bytes = (long) width * height * 4;
        if (readBack == null) {
            readBack = HostBuffer.allocate(bytes);
        }
        ByteBuffer pixels = readBack.rewound();
        Gl.glBindFramebuffer(Gl.GL_FRAMEBUFFER, framebuffer);
        Gl.glPixelStorei(Gl.GL_PACK_ALIGNMENT, 4);
        Gl.glReadPixels(0, 0, width, height, Gl.GL_RGBA, Gl.GL_UNSIGNED_BYTE, pixels);
        return new FrameCapture(width, height, pixels, hash(pixels), coverage(pixels));
    }

    @Override
    public void close() {
        Gl.glDeleteFramebuffers(1, new int[] {framebuffer}, 0);
        Gl.glDeleteTextures(1, new int[] {colorTexture}, 0);
        if (depthBuffer != 0) {
            Gl.glDeleteRenderbuffers(1, new int[] {depthBuffer}, 0);
        }
        if (readBack != null) {
            readBack.close();
            readBack = null;
        }
    }

    /** First 16 hex digits (lower case) of the SHA-256 of the whole buffer, as the .NET engine prints it. */
    static String hash(ByteBuffer data) {
        try {
            MessageDigest sha = MessageDigest.getInstance("SHA-256");
            ByteBuffer view = data.duplicate();
            ((java.nio.Buffer) view).clear();
            sha.update(view);
            return hex16(sha.digest());
        } catch (NoSuchAlgorithmException e) {
            throw new IllegalStateException(e);
        }
    }

    static String hex16(byte[] digest) {
        StringBuilder text = new StringBuilder(16);
        for (int i = 0; i < 8; i++) {
            text.append(Character.forDigit((digest[i] >> 4) & 0xF, 16)).append(Character.forDigit(digest[i] & 0xF, 16));
        }
        return text.toString();
    }

    /** Fraction of pixels that differ from the most common value (the background). */
    static double coverage(ByteBuffer data) {
        ByteBuffer view = data.duplicate().order(ByteOrder.LITTLE_ENDIAN);
        ((java.nio.Buffer) view).clear();
        IntBuffer words = view.asIntBuffer();
        int count = words.limit();
        if (count == 0) {
            return 0;
        }

        // The corners are background in most scenes; take the most frequent of the four as the reference (ties: the
        // first one, like the .NET GroupBy/OrderByDescending).
        int[] corners = {words.get(0), words.get(count - 1), words.get(Math.min(count - 1, 1)), words.get(count / 2)};
        int background = corners[0];
        int best = 0;
        for (int i = 0; i < corners.length; i++) {
            boolean seenBefore = false;
            for (int j = 0; j < i; j++) {
                seenBefore |= corners[j] == corners[i];
            }
            if (seenBefore) {
                continue;
            }
            int occurrences = 0;
            for (int corner : corners) {
                occurrences += corner == corners[i] ? 1 : 0;
            }
            if (occurrences > best) {
                best = occurrences;
                background = corners[i];
            }
        }

        int[] chunk = new int[Math.min(count, 1 << 16)];
        long different = 0;
        for (int done = 0; done < count; done += chunk.length) {
            int length = Math.min(chunk.length, count - done);
            words.get(chunk, 0, length);
            for (int i = 0; i < length; i++) {
                if (chunk[i] != background) {
                    different++;
                }
            }
        }
        return different / (double) count;
    }
}
