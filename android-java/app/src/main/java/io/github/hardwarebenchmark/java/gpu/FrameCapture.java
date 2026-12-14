package io.github.hardwarebenchmark.java.gpu;

import java.nio.ByteBuffer;

/**
 * A frame read back from the GPU: RGBA8 pixels (bottom row first), their hash and the fraction of pixels drawn. The
 * pixels live in the render target's read-back buffer and are valid until its next capture.
 */
final class FrameCapture {
    final int width;
    final int height;
    final ByteBuffer pixels;
    final String hash;
    final double coverage;

    FrameCapture(int width, int height, ByteBuffer pixels, String hash, double coverage) {
        this.width = width;
        this.height = height;
        this.pixels = pixels;
        this.hash = hash;
        this.coverage = coverage;
    }

    /** RGB of the pixel at (x, y), y counted from the bottom row (OpenGL window coordinates). */
    int[] pixel(int x, int y) {
        int offset = (y * width + x) * 4;
        return new int[] {pixels.get(offset) & 0xFF, pixels.get(offset + 1) & 0xFF, pixels.get(offset + 2) & 0xFF};
    }
}
