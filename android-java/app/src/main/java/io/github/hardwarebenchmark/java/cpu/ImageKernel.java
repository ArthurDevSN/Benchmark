package io.github.hardwarebenchmark.java.cpu;

import io.github.hardwarebenchmark.java.core.ComputeKernel;
import io.github.hardwarebenchmark.java.core.DeterministicRandom;
import io.github.hardwarebenchmark.java.core.Hashing;

/** Separable 5-tap Gaussian blur (fixed point) and Sobel edge detection on a 1024×512 RGBA image. */
public final class ImageKernel extends ComputeKernel {
    public static final int WIDTH = 1024;
    public static final int HEIGHT = 512;

    private final byte[] source = new byte[WIDTH * HEIGHT * 4];
    private final char[] horizontal = new char[WIDTH * HEIGHT * 4];
    private final byte[] blurred = new byte[WIDTH * HEIGHT * 4];
    private final byte[] luma = new byte[WIDTH * HEIGHT];
    private final byte[] edges = new byte[WIDTH * HEIGHT];

    public ImageKernel() {
        DeterministicRandom random = new DeterministicRandom(0x1AA6E);
        for (int y = 0; y < HEIGHT; y++) {
            for (int x = 0; x < WIDTH; x++) {
                int i = ((y * WIDTH) + x) * 4;
                int noise = random.nextInt(48);
                source[i] = (byte) Math.min(255, ((x * 255) / WIDTH) + noise);
                source[i + 1] = (byte) Math.min(255, ((y * 255) / HEIGHT) + noise);
                source[i + 2] = (byte) (((((x / 32) + (y / 32)) & 1) * 200) + (noise / 2));
                source[i + 3] = (byte) 255;
            }
        }
        knownAnswer = KnownAnswers.IMAGE;
    }

    @Override
    public double workPerRepetition() {
        return (double) WIDTH * HEIGHT;
    }

    @Override
    protected long runOnce() {
        final int stride = WIDTH * 4;
        byte[] src = source;
        char[] h = horizontal;
        for (int y = 0; y < HEIGHT; y++) {
            int row = y * stride;
            for (int x = 0; x < stride; x++) {
                int x0 = Math.max(x - 8, x & 3);
                int x1 = Math.max(x - 4, x & 3);
                int x3 = Math.min(x + 4, stride - 4 + (x & 3));
                int x4 = Math.min(x + 8, stride - 4 + (x & 3));
                h[row + x] = (char) ((src[row + x0] & 0xFF) + (4 * (src[row + x1] & 0xFF)) + (6 * (src[row + x] & 0xFF))
                        + (4 * (src[row + x3] & 0xFF)) + (src[row + x4] & 0xFF));
            }
        }
        byte[] b = blurred;
        for (int y = 0; y < HEIGHT; y++) {
            int r0 = Math.max(y - 2, 0) * stride;
            int r1 = Math.max(y - 1, 0) * stride;
            int r2 = y * stride;
            int r3 = Math.min(y + 1, HEIGHT - 1) * stride;
            int r4 = Math.min(y + 2, HEIGHT - 1) * stride;
            for (int x = 0; x < stride; x++) {
                b[r2 + x] = (byte) ((h[r0 + x] + (4 * h[r1 + x]) + (6 * h[r2 + x]) + (4 * h[r3 + x]) + h[r4 + x] + 128) >> 8);
            }
        }
        byte[] luma = this.luma;
        for (int p = 0; p < WIDTH * HEIGHT; p++) {
            luma[p] = (byte) ((((b[4 * p] & 0xFF) * 77) + ((b[(4 * p) + 1] & 0xFF) * 150) + ((b[(4 * p) + 2] & 0xFF) * 29)) >> 8);
        }
        byte[] edges = this.edges;
        for (int y = 1; y < HEIGHT - 1; y++) {
            for (int x = 1; x < WIDTH - 1; x++) {
                int c = (y * WIDTH) + x;
                int gx = (luma[c - WIDTH + 1] & 0xFF) + (2 * (luma[c + 1] & 0xFF)) + (luma[c + WIDTH + 1] & 0xFF)
                        - (luma[c - WIDTH - 1] & 0xFF) - (2 * (luma[c - 1] & 0xFF)) - (luma[c + WIDTH - 1] & 0xFF);
                int gy = (luma[c + WIDTH - 1] & 0xFF) + (2 * (luma[c + WIDTH] & 0xFF)) + (luma[c + WIDTH + 1] & 0xFF)
                        - (luma[c - WIDTH - 1] & 0xFF) - (2 * (luma[c - WIDTH] & 0xFF)) - (luma[c - WIDTH + 1] & 0xFF);
                edges[c] = (byte) Math.min(255, (Math.abs(gx) + Math.abs(gy)) >> 2);
            }
        }
        return mix(Hashing.wordHash(edges), Hashing.wordHash(b));
    }
}
