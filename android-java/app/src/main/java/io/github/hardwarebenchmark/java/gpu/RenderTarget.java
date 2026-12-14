package io.github.hardwarebenchmark.java.gpu;

import android.opengl.GLES20;
import android.opengl.GLES30;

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
        GLES20.glGenTextures(1, name, 0);
        int color = name[0];
        GLES20.glBindTexture(GLES20.GL_TEXTURE_2D, color);
        GLES20.glTexImage2D(GLES20.GL_TEXTURE_2D, 0, GLES30.GL_RGBA8, width, height, 0, GLES20.GL_RGBA, GLES20.GL_UNSIGNED_BYTE, null);
        GLES20.glTexParameteri(GLES20.GL_TEXTURE_2D, GLES20.GL_TEXTURE_MIN_FILTER, GLES20.GL_LINEAR);
        GLES20.glTexParameteri(GLES20.GL_TEXTURE_2D, GLES20.GL_TEXTURE_MAG_FILTER, GLES20.GL_LINEAR);
        GLES20.glTexParameteri(GLES20.GL_TEXTURE_2D, GLES20.GL_TEXTURE_WRAP_S, GLES20.GL_CLAMP_TO_EDGE);
        GLES20.glTexParameteri(GLES20.GL_TEXTURE_2D, GLES20.GL_TEXTURE_WRAP_T, GLES20.GL_CLAMP_TO_EDGE);
        GLES20.glBindTexture(GLES20.GL_TEXTURE_2D, 0);

        int depthBuffer = 0;
        if (depth) {
            GLES20.glGenRenderbuffers(1, name, 0);
            depthBuffer = name[0];
            GLES20.glBindRenderbuffer(GLES20.GL_RENDERBUFFER, depthBuffer);
            GLES20.glRenderbufferStorage(GLES20.GL_RENDERBUFFER, GLES30.GL_DEPTH_COMPONENT24, width, height);
            GLES20.glBindRenderbuffer(GLES20.GL_RENDERBUFFER, 0);
        }

        GLES20.glGenFramebuffers(1, name, 0);
        int framebuffer = name[0];
        GLES20.glBindFramebuffer(GLES20.GL_FRAMEBUFFER, framebuffer);
        GLES20.glFramebufferTexture2D(GLES20.GL_FRAMEBUFFER, GLES20.GL_COLOR_ATTACHMENT0, GLES20.GL_TEXTURE_2D, color, 0);
        if (depth) {
            GLES20.glFramebufferRenderbuffer(GLES20.GL_FRAMEBUFFER, GLES20.GL_DEPTH_ATTACHMENT, GLES20.GL_RENDERBUFFER, depthBuffer);
        }

        RenderTarget target = new RenderTarget(width, height, framebuffer, color, depthBuffer);
        try {
            device.checkError("Allocating a " + width + "×" + height + " render target");
            int status = GLES20.glCheckFramebufferStatus(GLES20.GL_FRAMEBUFFER);
            if (status != GLES20.GL_FRAMEBUFFER_COMPLETE) {
                throw new GpuWorkloadException("The " + width + "×" + height + " render target is incomplete (" + GlNames.of(status) + ").");
            }
        } catch (RuntimeException e) {
            target.close();
            throw e;
        }
        return target;
    }

    void bind() {
        GLES20.glBindFramebuffer(GLES20.GL_FRAMEBUFFER, framebuffer);
        GLES20.glViewport(0, 0, width, height);
    }

    /** Reads the frame back (after the GPU finished it) and hashes it. Never part of a measured interval. */
    FrameCapture capture() {
        long bytes = (long) width * height * 4;
        if (readBack == null) {
            readBack = HostBuffer.allocate(bytes);
        }
        ByteBuffer pixels = readBack.rewound();
        GLES20.glBindFramebuffer(GLES20.GL_FRAMEBUFFER, framebuffer);
        GLES20.glPixelStorei(GLES20.GL_PACK_ALIGNMENT, 4);
        GLES20.glReadPixels(0, 0, width, height, GLES20.GL_RGBA, GLES20.GL_UNSIGNED_BYTE, pixels);
        return new FrameCapture(width, height, pixels, hash(pixels), coverage(pixels));
    }

    @Override
    public void close() {
        GLES20.glDeleteFramebuffers(1, new int[] {framebuffer}, 0);
        GLES20.glDeleteTextures(1, new int[] {colorTexture}, 0);
        if (depthBuffer != 0) {
            GLES20.glDeleteRenderbuffers(1, new int[] {depthBuffer}, 0);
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
