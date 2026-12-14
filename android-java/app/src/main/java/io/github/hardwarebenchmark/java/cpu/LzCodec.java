package io.github.hardwarebenchmark.java.cpu;

import io.github.hardwarebenchmark.java.core.DeterministicRandom;
import io.github.hardwarebenchmark.java.core.Hashing;
import java.util.Arrays;

/** LZ4-style LZ77 codec (hash table of 2^16 entries, minimum match 4, 64 KiB window), as in the .NET engine. */
final class LzCodec {
    private static final int MIN_MATCH = 4;
    private static final int HASH_LOG = 16;
    private static final int MAX_OFFSET = 65535;
    private static final int LAST_LITERALS = 5;

    private LzCodec() {
    }

    static int maxCompressedSize(int length) {
        return length + (length / 255) + 16;
    }

    static int compress(byte[] src, byte[] dst, int[] table) {
        Arrays.fill(table, 0);
        int ip = 0;
        int anchor = 0;
        int op = 0;
        int limit = src.length - 12;
        while (ip < limit) {
            int sequence = Hashing.readIntLE(src, ip);
            int h = (sequence * 0x9E3779B1) >>> (32 - HASH_LOG);
            int candidate = table[h] - 1;
            table[h] = ip + 1;
            if (candidate >= 0 && ip - candidate <= MAX_OFFSET && Hashing.readIntLE(src, candidate) == sequence) {
                int matchLength = MIN_MATCH;
                int maxLength = src.length - LAST_LITERALS - ip;
                while (matchLength < maxLength && src[candidate + matchLength] == src[ip + matchLength]) {
                    matchLength++;
                }
                op = emitSequence(dst, op, src, anchor, ip - anchor, ip - candidate, matchLength);
                ip += matchLength;
                anchor = ip;
            } else {
                ip++;
            }
        }
        return emitLastLiterals(dst, op, src, anchor, src.length - anchor);
    }

    static int decompress(byte[] src, int srcLength, byte[] dst) {
        int ip = 0;
        int op = 0;
        while (ip < srcLength) {
            int token = src[ip++] & 0xFF;
            int literalLength = token >>> 4;
            if (literalLength == 15) {
                int b;
                do {
                    b = src[ip++] & 0xFF;
                    literalLength += b;
                } while (b == 255);
            }
            System.arraycopy(src, ip, dst, op, literalLength);
            ip += literalLength;
            op += literalLength;
            if (ip >= srcLength) {
                break;
            }
            int offset = (src[ip] & 0xFF) | ((src[ip + 1] & 0xFF) << 8);
            ip += 2;
            int matchLength = token & 15;
            if (matchLength == 15) {
                int b;
                do {
                    b = src[ip++] & 0xFF;
                    matchLength += b;
                } while (b == 255);
            }
            matchLength += MIN_MATCH;
            int from = op - offset;
            if (offset >= matchLength) {
                System.arraycopy(dst, from, dst, op, matchLength);
            } else {
                for (int k = 0; k < matchLength; k++) {
                    dst[op + k] = dst[from + k];
                }
            }
            op += matchLength;
        }
        return op;
    }

    private static int emitSequence(byte[] dst, int op, byte[] src, int literalStart, int literalLength, int offset, int matchLength) {
        int lengthCode = matchLength - MIN_MATCH;
        int token = op++;
        dst[token] = (byte) ((Math.min(literalLength, 15) << 4) | Math.min(lengthCode, 15));
        op = writeLength(dst, op, literalLength);
        System.arraycopy(src, literalStart, dst, op, literalLength);
        op += literalLength;
        dst[op++] = (byte) offset;
        dst[op++] = (byte) (offset >>> 8);
        if (lengthCode >= 15) {
            op = writeExtra(dst, op, lengthCode - 15);
        }
        return op;
    }

    private static int emitLastLiterals(byte[] dst, int op, byte[] src, int literalStart, int literalLength) {
        dst[op++] = (byte) (Math.min(literalLength, 15) << 4);
        op = writeLength(dst, op, literalLength);
        System.arraycopy(src, literalStart, dst, op, literalLength);
        return op + literalLength;
    }

    private static int writeLength(byte[] dst, int op, int length) {
        return length >= 15 ? writeExtra(dst, op, length - 15) : op;
    }

    private static int writeExtra(byte[] dst, int op, int remaining) {
        while (remaining >= 255) {
            dst[op++] = (byte) 255;
            remaining -= 255;
        }
        dst[op++] = (byte) remaining;
        return op;
    }

    /** Text-like corpus: words from a skewed vocabulary, sentences, numbers and line breaks. */
    static byte[] buildCorpus(int length, long seed) {
        DeterministicRandom random = new DeterministicRandom(seed);
        String[] syllables = {"ka", "lo", "mer", "tan", "zi", "por", "ne", "qua", "dri", "vel", "sun", "tor", "ax", "bel", "chi", "dom", "fen", "gar"};
        String[] vocabulary = new String[512];
        for (int i = 0; i < vocabulary.length; i++) {
            int count = 1 + random.nextInt(4);
            StringBuilder builder = new StringBuilder();
            for (int s = 0; s < count; s++) {
                builder.append(syllables[random.nextInt(syllables.length)]);
            }
            vocabulary[i] = builder.toString();
        }
        byte[] output = new byte[length];
        int position = 0;
        int wordsInSentence = 0;
        while (position < length) {
            double r = random.nextDouble();
            String word = vocabulary[(int) (r * r * r * vocabulary.length)];
            if (random.nextInt(40) == 0) {
                word = Integer.toString(random.nextInt(100_000));
            }
            for (int c = 0; c < word.length(); c++) {
                if (position >= length) {
                    break;
                }
                char ch = word.charAt(c);
                output[position++] = (byte) (wordsInSentence == 0 ? Character.toUpperCase(ch) : ch);
                wordsInSentence = Math.max(wordsInSentence, 1);
            }
            if (position >= length) {
                break;
            }
            if (++wordsInSentence > 6 + random.nextInt(10)) {
                output[position++] = (byte) (random.nextInt(8) == 0 ? '\n' : '.');
                wordsInSentence = 0;
            } else {
                output[position++] = (byte) (random.nextInt(12) == 0 ? ',' : ' ');
            }
        }
        return output;
    }
}
