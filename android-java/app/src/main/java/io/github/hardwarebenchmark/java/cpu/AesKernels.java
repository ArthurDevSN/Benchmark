package io.github.hardwarebenchmark.java.cpu;

import io.github.hardwarebenchmark.java.core.ComputeKernel;
import io.github.hardwarebenchmark.java.core.DeterministicRandom;
import io.github.hardwarebenchmark.java.core.Hashing;
import io.github.hardwarebenchmark.java.core.KernelValidation;
import java.security.GeneralSecurityException;
import java.util.Arrays;
import javax.crypto.Cipher;
import javax.crypto.ShortBufferException;
import javax.crypto.spec.IvParameterSpec;
import javax.crypto.spec.SecretKeySpec;

/** AES-256-CTR over 128 KiB: portable T-tables, and the platform cipher (hardware AES through the crypto provider). */
public final class AesKernels {
    public static final int BUFFER_SIZE = 128 * 1024;

    private AesKernels() {
    }

    /** Key, nonce and data generated exactly as in the .NET engine. */
    private static final class Material {
        final byte[] key = new byte[32];
        final byte[] nonce = new byte[12];
        final byte[] input = new byte[BUFFER_SIZE];

        Material() {
            DeterministicRandom random = new DeterministicRandom(0xAE5256);
            random.fill(key, 0, key.length);
            random.fill(nonce, 0, nonce.length);
            random.fill(input, 0, input.length);
        }
    }

    private static long checksum(byte[] output) {
        return Hashing.fnv(output, 0, 64) ^ Hashing.readLongLE(output, output.length - 8);
    }

    /** Portable AES: the round function with lookup tables, in plain Java. */
    public static final class Software extends ComputeKernel {
        private final Material material = new Material();
        private final int[] roundKeys;
        private final byte[] output = new byte[BUFFER_SIZE];
        private final byte[] counter = new byte[16];
        private final byte[] keystream = new byte[16];

        public Software() {
            if (!Aes256.selfTest()) {
                throw new IllegalStateException("AES-256 software implementation failed the FIPS-197 known answer test.");
            }
            roundKeys = Aes256.expandKey(material.key);
        }

        @Override
        public double workPerRepetition() {
            return BUFFER_SIZE;
        }

        @Override
        protected long runOnce() {
            byte[] input = material.input;
            for (int block = 0; block < BUFFER_SIZE / 16; block++) {
                Aes256.counterBlock(material.nonce, block, counter, 0);
                Aes256.encryptBlock(roundKeys, counter, 0, keystream, 0);
                int offset = block * 16;
                for (int i = 0; i < 16; i++) {
                    output[offset + i] = (byte) (input[offset + i] ^ keystream[i]);
                }
            }
            return checksum(output);
        }

        @Override
        public KernelValidation validateOutput() {
            byte[] reference = Aes256.platformCtrReference(material.key, material.nonce, material.input, 4096);
            return Arrays.equals(Arrays.copyOf(output, 4096), reference)
                    ? KernelValidation.PASSED
                    : KernelValidation.failed("AES-CTR output differs from the platform AES implementation.");
        }
    }

    /**
     * Platform AES-256-CTR (javax.crypto). On Android the provider is Conscrypt (BoringSSL), which uses the ARMv8 AES
     * instructions. The initial counter is nonce || 0, so the keystream is identical to the portable kernel's.
     */
    public static final class Platform extends ComputeKernel {
        private final Material material = new Material();
        private final byte[] output = new byte[BUFFER_SIZE];
        private final Cipher cipher;
        private final SecretKeySpec key;
        private final IvParameterSpec iv;

        public Platform() {
            key = new SecretKeySpec(material.key, "AES");
            iv = new IvParameterSpec(Arrays.copyOf(material.nonce, 16));
            try {
                cipher = Cipher.getInstance("AES/CTR/NoPadding");
            } catch (GeneralSecurityException e) {
                throw new IllegalStateException("AES/CTR/NoPadding is not available.", e);
            }
        }

        /** "AndroidOpenSSL", "SunJCE"...: the provider that implements the cipher. */
        public static String providerName() {
            try {
                return Cipher.getInstance("AES/CTR/NoPadding").getProvider().getName();
            } catch (GeneralSecurityException e) {
                return "unavailable";
            }
        }

        @Override
        public double workPerRepetition() {
            return BUFFER_SIZE;
        }

        @Override
        protected long runOnce() {
            try {
                cipher.init(Cipher.ENCRYPT_MODE, key, iv);
                int written = cipher.doFinal(material.input, 0, BUFFER_SIZE, output, 0);
                if (written != BUFFER_SIZE) {
                    throw new IllegalStateException("The cipher produced " + written + " bytes instead of " + BUFFER_SIZE + ".");
                }
            } catch (ShortBufferException e) {
                throw new IllegalStateException(e);
            } catch (GeneralSecurityException e) {
                throw new IllegalStateException(e);
            }
            return checksum(output);
        }

        @Override
        public KernelValidation validateOutput() {
            byte[] reference = Aes256.platformCtrReference(material.key, material.nonce, material.input, 4096);
            if (!Arrays.equals(Arrays.copyOf(output, 4096), reference)) {
                return KernelValidation.failed("Platform AES-CTR output differs from the ECB keystream reference.");
            }
            // The portable implementation must agree too (independent check of the whole buffer's first blocks).
            Software software = new Software();
            software.runOnce();
            return Arrays.equals(software.output, output)
                    ? KernelValidation.PASSED
                    : KernelValidation.failed("Platform AES-CTR output differs from the portable implementation.");
        }
    }
}
