package io.github.hardwarebenchmark.java.cpu;

import android.annotation.SuppressLint;
import java.security.GeneralSecurityException;
import javax.crypto.Cipher;
import javax.crypto.spec.SecretKeySpec;

/** Portable AES-256 with T-tables (FIPS-197), the same implementation as the .NET engine's. */
final class Aes256 {
    static final int ROUNDS = 14;
    static final byte[] SBOX = buildSBox();
    static final int[] TE0 = new int[256];
    static final int[] TE1 = new int[256];
    static final int[] TE2 = new int[256];
    static final int[] TE3 = new int[256];

    static {
        for (int i = 0; i < 256; i++) {
            int s = SBOX[i] & 0xFF;
            int s2 = xtime(s);
            int s3 = s2 ^ s;
            int word = (s2 << 24) | (s << 16) | (s << 8) | s3;
            TE0[i] = word;
            TE1[i] = Integer.rotateRight(word, 8);
            TE2[i] = Integer.rotateRight(word, 16);
            TE3[i] = Integer.rotateRight(word, 24);
        }
    }

    private Aes256() {
    }

    static byte[] testKey() {
        byte[] key = new byte[32];
        for (int i = 0; i < 32; i++) {
            key[i] = (byte) i;
        }
        return key;
    }

    private static int xtime(int b) {
        return ((b << 1) ^ ((b & 0x80) != 0 ? 0x1B : 0)) & 0xFF;
    }

    private static byte[] buildSBox() {
        byte[] sbox = new byte[256];
        int p = 1;
        int q = 1;
        do {
            p = (p ^ (p << 1) ^ ((p & 0x80) != 0 ? 0x1B : 0)) & 0xFF;
            q ^= (q << 1) & 0xFF;
            q ^= (q << 2) & 0xFF;
            q ^= (q << 4) & 0xFF;
            if ((q & 0x80) != 0) {
                q ^= 0x09;
            }
            int x = q ^ rotl8(q, 1) ^ rotl8(q, 2) ^ rotl8(q, 3) ^ rotl8(q, 4);
            sbox[p] = (byte) (x ^ 0x63);
        } while (p != 1);
        sbox[0] = 0x63;
        return sbox;
    }

    private static int rotl8(int value, int shift) {
        return ((value << shift) | (value >>> (8 - shift))) & 0xFF;
    }

    static int[] expandKey(byte[] key) {
        if (key.length != 32) {
            throw new IllegalArgumentException("AES-256 requires a 32-byte key.");
        }
        int[] rk = new int[4 * (ROUNDS + 1)];
        for (int i = 0; i < 8; i++) {
            rk[i] = readIntBE(key, 4 * i);
        }
        int rcon = 0x01;
        for (int i = 8; i < rk.length; i++) {
            int temp = rk[i - 1];
            if (i % 8 == 0) {
                temp = subWord(Integer.rotateLeft(temp, 8)) ^ (rcon << 24);
                rcon = xtime(rcon);
            } else if (i % 8 == 4) {
                temp = subWord(temp);
            }
            rk[i] = rk[i - 8] ^ temp;
        }
        return rk;
    }

    private static int subWord(int w) {
        return ((SBOX[w >>> 24] & 0xFF) << 24) | ((SBOX[(w >>> 16) & 0xFF] & 0xFF) << 16)
                | ((SBOX[(w >>> 8) & 0xFF] & 0xFF) << 8) | (SBOX[w & 0xFF] & 0xFF);
    }

    static void encryptBlock(int[] rk, byte[] input, int inputOffset, byte[] output, int outputOffset) {
        int s0 = readIntBE(input, inputOffset) ^ rk[0];
        int s1 = readIntBE(input, inputOffset + 4) ^ rk[1];
        int s2 = readIntBE(input, inputOffset + 8) ^ rk[2];
        int s3 = readIntBE(input, inputOffset + 12) ^ rk[3];
        int[] te0 = TE0;
        int[] te1 = TE1;
        int[] te2 = TE2;
        int[] te3 = TE3;
        for (int r = 1; r < ROUNDS; r++) {
            int k = 4 * r;
            int t0 = te0[s0 >>> 24] ^ te1[(s1 >>> 16) & 0xFF] ^ te2[(s2 >>> 8) & 0xFF] ^ te3[s3 & 0xFF] ^ rk[k];
            int t1 = te0[s1 >>> 24] ^ te1[(s2 >>> 16) & 0xFF] ^ te2[(s3 >>> 8) & 0xFF] ^ te3[s0 & 0xFF] ^ rk[k + 1];
            int t2 = te0[s2 >>> 24] ^ te1[(s3 >>> 16) & 0xFF] ^ te2[(s0 >>> 8) & 0xFF] ^ te3[s1 & 0xFF] ^ rk[k + 2];
            int t3 = te0[s3 >>> 24] ^ te1[(s0 >>> 16) & 0xFF] ^ te2[(s1 >>> 8) & 0xFF] ^ te3[s2 & 0xFF] ^ rk[k + 3];
            s0 = t0;
            s1 = t1;
            s2 = t2;
            s3 = t3;
        }
        byte[] sbox = SBOX;
        int f = 4 * ROUNDS;
        int o0 = ((sbox[s0 >>> 24] & 0xFF) << 24) ^ ((sbox[(s1 >>> 16) & 0xFF] & 0xFF) << 16) ^ ((sbox[(s2 >>> 8) & 0xFF] & 0xFF) << 8) ^ (sbox[s3 & 0xFF] & 0xFF) ^ rk[f];
        int o1 = ((sbox[s1 >>> 24] & 0xFF) << 24) ^ ((sbox[(s2 >>> 16) & 0xFF] & 0xFF) << 16) ^ ((sbox[(s3 >>> 8) & 0xFF] & 0xFF) << 8) ^ (sbox[s0 & 0xFF] & 0xFF) ^ rk[f + 1];
        int o2 = ((sbox[s2 >>> 24] & 0xFF) << 24) ^ ((sbox[(s3 >>> 16) & 0xFF] & 0xFF) << 16) ^ ((sbox[(s0 >>> 8) & 0xFF] & 0xFF) << 8) ^ (sbox[s1 & 0xFF] & 0xFF) ^ rk[f + 2];
        int o3 = ((sbox[s3 >>> 24] & 0xFF) << 24) ^ ((sbox[(s0 >>> 16) & 0xFF] & 0xFF) << 16) ^ ((sbox[(s1 >>> 8) & 0xFF] & 0xFF) << 8) ^ (sbox[s2 & 0xFF] & 0xFF) ^ rk[f + 3];
        writeIntBE(output, outputOffset, o0);
        writeIntBE(output, outputOffset + 4, o1);
        writeIntBE(output, outputOffset + 8, o2);
        writeIntBE(output, outputOffset + 12, o3);
    }

    /** FIPS-197 appendix C.3 known answer. */
    static boolean selfTest() {
        int[] rk = expandKey(testKey());
        byte[] plain = hex("00112233445566778899aabbccddeeff");
        byte[] expected = hex("8ea2b7ca516745bfeafc49904b496089");
        byte[] output = new byte[16];
        encryptBlock(rk, plain, 0, output, 0);
        return java.util.Arrays.equals(output, expected);
    }

    /** Counter block: 12-byte nonce followed by a 32-bit big-endian block counter. */
    static void counterBlock(byte[] nonce, int counter, byte[] block, int offset) {
        System.arraycopy(nonce, 0, block, offset, 12);
        writeIntBE(block, offset + 12, counter);
    }

    /** CTR output computed with the platform AES (ECB of the counter blocks), for validation. */
    @SuppressLint("GetInstance") // ECB of counter blocks is how CTR mode is built: nothing is encrypted with ECB itself
    static byte[] platformCtrReference(byte[] key, byte[] nonce, byte[] input, int length) {
        int blocks = length / 16;
        byte[] counters = new byte[blocks * 16];
        for (int b = 0; b < blocks; b++) {
            counterBlock(nonce, b, counters, b * 16);
        }
        byte[] keystream;
        try {
            Cipher cipher = Cipher.getInstance("AES/ECB/NoPadding");
            cipher.init(Cipher.ENCRYPT_MODE, new SecretKeySpec(key, "AES"));
            keystream = cipher.doFinal(counters);
        } catch (GeneralSecurityException e) {
            throw new IllegalStateException("The platform AES implementation is not available.", e);
        }
        byte[] output = new byte[length];
        for (int i = 0; i < length; i++) {
            output[i] = (byte) (input[i] ^ keystream[i]);
        }
        return output;
    }

    static int readIntBE(byte[] data, int offset) {
        return ((data[offset] & 0xFF) << 24) | ((data[offset + 1] & 0xFF) << 16) | ((data[offset + 2] & 0xFF) << 8) | (data[offset + 3] & 0xFF);
    }

    static void writeIntBE(byte[] data, int offset, int value) {
        data[offset] = (byte) (value >>> 24);
        data[offset + 1] = (byte) (value >>> 16);
        data[offset + 2] = (byte) (value >>> 8);
        data[offset + 3] = (byte) value;
    }

    static byte[] hex(String text) {
        byte[] bytes = new byte[text.length() / 2];
        for (int i = 0; i < bytes.length; i++) {
            bytes[i] = (byte) Integer.parseInt(text.substring(2 * i, (2 * i) + 2), 16);
        }
        return bytes;
    }
}
