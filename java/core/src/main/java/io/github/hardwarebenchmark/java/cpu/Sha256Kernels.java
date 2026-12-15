package io.github.hardwarebenchmark.java.cpu;

import io.github.hardwarebenchmark.java.core.ComputeKernel;
import io.github.hardwarebenchmark.java.core.DeterministicRandom;
import io.github.hardwarebenchmark.java.core.Hashing;
import io.github.hardwarebenchmark.java.core.KernelValidation;
import java.nio.charset.StandardCharsets;
import java.security.DigestException;
import java.security.MessageDigest;
import java.security.NoSuchAlgorithmException;
import java.util.Arrays;

/** SHA-256 over 256 KiB: portable FIPS 180-4 code, and the platform MessageDigest. */
public final class Sha256Kernels {
    public static final int BUFFER_SIZE = 256 * 1024;

    private static final int[] K = {
        0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1, 0x923f82a4, 0xab1c5ed5,
        0xd807aa98, 0x12835b01, 0x243185be, 0x550c7dc3, 0x72be5d74, 0x80deb1fe, 0x9bdc06a7, 0xc19bf174,
        0xe49b69c1, 0xefbe4786, 0x0fc19dc6, 0x240ca1cc, 0x2de92c6f, 0x4a7484aa, 0x5cb0a9dc, 0x76f988da,
        0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7, 0xc6e00bf3, 0xd5a79147, 0x06ca6351, 0x14292967,
        0x27b70a85, 0x2e1b2138, 0x4d2c6dfc, 0x53380d13, 0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85,
        0xa2bfe8a1, 0xa81a664b, 0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070,
        0x19a4c116, 0x1e376c08, 0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a, 0x5b9cca4f, 0x682e6ff3,
        0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208, 0x90befffa, 0xa4506ceb, 0xbef9a3f7, 0xc67178f2,
    };

    private Sha256Kernels() {
    }

    /** Portable SHA-256 (the same code as the .NET engine's managed implementation). */
    static void hash(byte[] data, int length, byte[] digest) {
        hash(data, length, digest, new int[8], new int[64], new byte[128]);
    }

    /** As {@link #hash(byte[], int, byte[])} with caller-owned scratch buffers (no allocation in the measured loop). */
    static void hash(byte[] data, int length, byte[] digest, int[] state, int[] w, byte[] tail) {
        state[0] = 0x6a09e667;
        state[1] = 0xbb67ae85;
        state[2] = 0x3c6ef372;
        state[3] = 0xa54ff53a;
        state[4] = 0x510e527f;
        state[5] = 0x9b05688c;
        state[6] = 0x1f83d9ab;
        state[7] = 0x5be0cd19;
        int full = length / 64;
        for (int b = 0; b < full; b++) {
            compress(state, w, data, b * 64);
        }
        // Padding: 0x80, zeros, 64-bit big-endian bit length.
        Arrays.fill(tail, (byte) 0);
        int remaining = length - (full * 64);
        System.arraycopy(data, full * 64, tail, 0, remaining);
        tail[remaining] = (byte) 0x80;
        int tailLength = remaining + 9 <= 64 ? 64 : 128;
        long bits = (long) length * 8;
        for (int i = 0; i < 8; i++) {
            tail[tailLength - 1 - i] = (byte) (bits >>> (8 * i));
        }
        compress(state, w, tail, 0);
        if (tailLength == 128) {
            compress(state, w, tail, 64);
        }
        for (int i = 0; i < 8; i++) {
            Aes256.writeIntBE(digest, 4 * i, state[i]);
        }
    }

    private static void compress(int[] state, int[] w, byte[] block, int offset) {
        for (int t = 0; t < 16; t++) {
            w[t] = Aes256.readIntBE(block, offset + (4 * t));
        }
        for (int t = 16; t < 64; t++) {
            int s0 = Integer.rotateRight(w[t - 15], 7) ^ Integer.rotateRight(w[t - 15], 18) ^ (w[t - 15] >>> 3);
            int s1 = Integer.rotateRight(w[t - 2], 17) ^ Integer.rotateRight(w[t - 2], 19) ^ (w[t - 2] >>> 10);
            w[t] = w[t - 16] + s0 + w[t - 7] + s1;
        }
        int a = state[0];
        int b = state[1];
        int c = state[2];
        int d = state[3];
        int e = state[4];
        int f = state[5];
        int g = state[6];
        int h = state[7];
        int[] k = K;
        for (int t = 0; t < 64; t++) {
            int s1 = Integer.rotateRight(e, 6) ^ Integer.rotateRight(e, 11) ^ Integer.rotateRight(e, 25);
            int ch = (e & f) ^ (~e & g);
            int temp1 = h + s1 + ch + k[t] + w[t];
            int s0 = Integer.rotateRight(a, 2) ^ Integer.rotateRight(a, 13) ^ Integer.rotateRight(a, 22);
            int maj = (a & b) ^ (a & c) ^ (b & c);
            int temp2 = s0 + maj;
            h = g;
            g = f;
            f = e;
            e = d + temp1;
            d = c;
            c = b;
            b = a;
            a = temp1 + temp2;
        }
        state[0] += a;
        state[1] += b;
        state[2] += c;
        state[3] += d;
        state[4] += e;
        state[5] += f;
        state[6] += g;
        state[7] += h;
    }

    /** NIST known answers: "abc" and the empty message. */
    static boolean selfTest() {
        byte[] digest = new byte[32];
        byte[] abc = "abc".getBytes(StandardCharsets.US_ASCII);
        hash(abc, abc.length, digest);
        if (!Arrays.equals(digest, Aes256.hex("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"))) {
            return false;
        }
        hash(new byte[0], 0, digest);
        return Arrays.equals(digest, Aes256.hex("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"));
    }

    private static byte[] input() {
        byte[] input = new byte[BUFFER_SIZE];
        new DeterministicRandom(0x5A256).fill(input, 0, input.length);
        return input;
    }

    static MessageDigest platformDigest() {
        try {
            return MessageDigest.getInstance("SHA-256");
        } catch (NoSuchAlgorithmException e) {
            throw new IllegalStateException("SHA-256 is not available.", e);
        }
    }

    /** Portable SHA-256 in plain Java. */
    public static final class Portable extends ComputeKernel {
        private final byte[] input = input();
        private final byte[] digest = new byte[32];
        private final int[] state = new int[8];
        private final int[] w = new int[64];
        private final byte[] tail = new byte[128];

        public Portable() {
            if (!selfTest()) {
                throw new IllegalStateException("Portable SHA-256 failed the NIST known answer test.");
            }
        }

        @Override
        public double workPerRepetition() {
            return BUFFER_SIZE;
        }

        @Override
        protected long runOnce() {
            hash(input, input.length, digest, state, w, tail);
            return Hashing.readLongLE(digest, 0);
        }

        @Override
        public KernelValidation validateOutput() {
            return Arrays.equals(platformDigest().digest(input), digest)
                    ? KernelValidation.PASSED
                    : KernelValidation.failed("Portable SHA-256 digest differs from the platform implementation.");
        }
    }

    /** Platform SHA-256 (MessageDigest; Conscrypt/BoringSSL on Android, with the ARMv8 SHA-2 instructions). */
    public static final class Platform extends ComputeKernel {
        private final byte[] input = input();
        private final byte[] digest = new byte[32];
        private final MessageDigest sha = platformDigest();

        public static String providerName() {
            return platformDigest().getProvider().getName();
        }

        @Override
        public double workPerRepetition() {
            return BUFFER_SIZE;
        }

        @Override
        protected long runOnce() {
            sha.update(input, 0, input.length);
            try {
                sha.digest(digest, 0, digest.length);
            } catch (DigestException e) {
                throw new IllegalStateException(e);
            }
            return Hashing.readLongLE(digest, 0);
        }

        @Override
        public KernelValidation validateOutput() {
            byte[] portable = new byte[32];
            hash(input, input.length, portable);
            return Arrays.equals(portable, digest)
                    ? KernelValidation.PASSED
                    : KernelValidation.failed("Platform SHA-256 digest differs from the portable reference.");
        }
    }
}
