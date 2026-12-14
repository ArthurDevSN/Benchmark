package io.github.hardwarebenchmark.java.core;

/** The integer hashes the .NET engine uses for checksums (FNV-1a 64, WordHash, Mix), with identical results. */
public final class Hashing {
    public static final long FNV_OFFSET_BASIS = 0xCBF29CE484222325L;
    private static final long FNV_PRIME = 0x100000001B3L;

    private Hashing() {
    }

    /** FNV-1a over bytes. */
    public static long fnv(byte[] data, int offset, int length, long hash) {
        for (int i = offset; i < offset + length; i++) {
            hash = (hash ^ (data[i] & 0xFF)) * FNV_PRIME;
        }
        return hash;
    }

    public static long fnv(byte[] data, int offset, int length) {
        return fnv(data, offset, length, FNV_OFFSET_BASIS);
    }

    /** FNV-1a over the little-endian bytes of each value (the raw memory of a ulong[] in .NET). */
    public static long fnv(long[] data, int offset, int length, long hash) {
        for (int i = offset; i < offset + length; i++) {
            long value = data[i];
            for (int b = 0; b < 64; b += 8) {
                hash = (hash ^ ((value >>> b) & 0xFF)) * FNV_PRIME;
            }
        }
        return hash;
    }

    /** FNV-1a over the IEEE-754 bytes of each double (the raw memory of a double[] in .NET). */
    public static long fnv(double[] data, int offset, int length, long hash) {
        for (int i = offset; i < offset + length; i++) {
            long value = Double.doubleToRawLongBits(data[i]);
            for (int b = 0; b < 64; b += 8) {
                hash = (hash ^ ((value >>> b) & 0xFF)) * FNV_PRIME;
            }
        }
        return hash;
    }

    /** FNV-1a over the IEEE-754 bytes of each float. */
    public static long fnv(float[] data, int offset, int length, long hash) {
        for (int i = offset; i < offset + length; i++) {
            int value = Float.floatToRawIntBits(data[i]);
            for (int b = 0; b < 32; b += 8) {
                hash = (hash ^ ((value >>> b) & 0xFF)) * FNV_PRIME;
            }
        }
        return hash;
    }

    /** FNV-1a over a string's UTF-16 code units, as the .NET storage tests seed their generators. */
    public static long fnvChars(String text) {
        long hash = FNV_OFFSET_BASIS;
        for (int i = 0; i < text.length(); i++) {
            hash = (hash ^ text.charAt(i)) * FNV_PRIME;
        }
        return hash;
    }

    /** WordHash: 64-bit little-endian words, then the tail bytes. */
    public static long wordHash(byte[] data, int offset, int length) {
        long hash = 0x9E3779B97F4A7C15L ^ (long) length;
        int words = length / 8;
        for (int w = 0; w < words; w++) {
            hash = (hash ^ readLongLE(data, offset + (w * 8))) * 0xFF51AFD7ED558CCDL;
            hash ^= hash >>> 29;
        }
        for (int i = words * 8; i < length; i++) {
            hash = (hash ^ (data[offset + i] & 0xFF)) * 0xC4CEB9FE1A85EC53L;
        }
        return hash;
    }

    public static long wordHash(byte[] data) {
        return wordHash(data, 0, data.length);
    }

    /** ComputeKernel.Mix. */
    public static long mix(long hash, long value) {
        return ((hash ^ value) * 0x100000001B3L) + 0x9E3779B97F4A7C15L;
    }

    public static long readLongLE(byte[] data, int offset) {
        return (data[offset] & 0xFFL)
                | ((data[offset + 1] & 0xFFL) << 8)
                | ((data[offset + 2] & 0xFFL) << 16)
                | ((data[offset + 3] & 0xFFL) << 24)
                | ((data[offset + 4] & 0xFFL) << 32)
                | ((data[offset + 5] & 0xFFL) << 40)
                | ((data[offset + 6] & 0xFFL) << 48)
                | ((data[offset + 7] & 0xFFL) << 56);
    }

    public static int readIntLE(byte[] data, int offset) {
        return (data[offset] & 0xFF)
                | ((data[offset + 1] & 0xFF) << 8)
                | ((data[offset + 2] & 0xFF) << 16)
                | ((data[offset + 3] & 0xFF) << 24);
    }

    public static void writeLongLE(byte[] data, int offset, long value) {
        for (int b = 0; b < 8; b++) {
            data[offset + b] = (byte) (value >>> (8 * b));
        }
    }

    /** Lowercase hexadecimal of the first {@code chars / 2} bytes. */
    public static String hex(byte[] bytes, int chars) {
        StringBuilder builder = new StringBuilder(chars);
        for (int i = 0; builder.length() < chars && i < bytes.length; i++) {
            builder.append(Character.forDigit((bytes[i] >>> 4) & 0xF, 16)).append(Character.forDigit(bytes[i] & 0xF, 16));
        }
        return builder.toString();
    }

    public static String hex16(long value) {
        String text = Long.toHexString(value).toUpperCase(java.util.Locale.ROOT);
        return "0x" + "0000000000000000".substring(text.length()) + text;
    }
}
