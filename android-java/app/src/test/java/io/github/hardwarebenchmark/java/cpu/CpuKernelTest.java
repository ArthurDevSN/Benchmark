package io.github.hardwarebenchmark.java.cpu;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertTrue;

import io.github.hardwarebenchmark.java.core.CancellationToken;
import io.github.hardwarebenchmark.java.core.ComputeKernel;
import io.github.hardwarebenchmark.java.core.Hashing;
import io.github.hardwarebenchmark.java.core.Kernel;
import io.github.hardwarebenchmark.java.core.KernelValidation;
import io.github.hardwarebenchmark.java.core.ValidationStatus;
import org.junit.Test;

/**
 * The Java kernels must reproduce the .NET engine's checksums bit for bit: the known answers below are the .NET ones,
 * so a pass here means the two runtimes execute exactly the same work.
 */
public class CpuKernelTest {
    private static long once(Kernel kernel) {
        return kernel.execute(1, CancellationToken.NONE);
    }

    private static void assertKnownAnswer(ComputeKernel kernel, long expected) {
        long checksum = once(kernel);
        assertEquals("checksum " + Hashing.hex16(checksum), Hashing.hex16(expected), Hashing.hex16(checksum));
        assertEquals(ValidationStatus.Passed, kernel.validateChecksum(checksum, 1).status);
        assertEquals(ValidationStatus.Passed, kernel.validateChecksum(once(kernel) + checksum, 2).status);
        assertEquals(ValidationStatus.Passed, kernel.validateOutput().status);
        kernel.close();
    }

    @Test
    public void integerMatchesTheDotNetKnownAnswer() {
        assertKnownAnswer(new IntegerKernel(), KnownAnswers.INTEGER);
    }

    @Test
    public void compressionMatchesTheDotNetKnownAnswer() {
        assertKnownAnswer(new CompressionKernel(), KnownAnswers.COMPRESSION);
    }

    @Test
    public void sortMatchesTheDotNetKnownAnswer() {
        assertKnownAnswer(new SortKernel(), KnownAnswers.SORT);
    }

    @Test
    public void imageMatchesTheDotNetKnownAnswer() {
        assertKnownAnswer(new ImageKernel(), KnownAnswers.IMAGE);
    }

    @Test
    public void nQueensMatchesTheDotNetKnownAnswerOnOneAndManyThreads() {
        assertKnownAnswer(new NQueensKernel(1), KnownAnswers.NQUEENS);
        assertKnownAnswer(new NQueensKernel(4), KnownAnswers.NQUEENS);
    }

    @Test
    public void rayTracerMatchesTheDotNetImage() {
        RayTracerKernel kernel = new RayTracerKernel();
        long checksum = once(kernel);
        assertEquals(Hashing.hex16(KnownAnswers.RAY_TRACER), Hashing.hex16(checksum));
        assertEquals(ValidationStatus.Passed, kernel.validateOutput().status);
    }

    @Test
    public void floatingPointKernelsValidateAndAreDeterministic() {
        ComputeKernel[] kernels = {new NBodyKernel(), new FftKernel(), new SgemmKernel(), new SimdPolynomialKernel()};
        for (ComputeKernel kernel : kernels) {
            long first = once(kernel);
            assertEquals(ValidationStatus.Unverified, kernel.validateChecksum(first, 1).status);
            long two = kernel.execute(2, CancellationToken.NONE);
            KernelValidation repeat = kernel.validateChecksum(two, 2);
            assertEquals(kernel.getClass().getSimpleName() + ": " + repeat.message, ValidationStatus.Unverified, repeat.status);
            KernelValidation output = kernel.validateOutput();
            assertTrue(kernel.getClass().getSimpleName() + ": " + output.message, output.status != ValidationStatus.Failed);
        }
    }

    @Test
    public void aesMatchesFips197AndThePlatformCipher() {
        assertTrue(Aes256.selfTest());
        AesKernels.Software software = new AesKernels.Software();
        long s = once(software);
        assertEquals(software.validateOutput().message, ValidationStatus.Passed, software.validateOutput().status);
        AesKernels.Platform platform = new AesKernels.Platform();
        long p = once(platform);
        assertEquals(platform.validateOutput().message, ValidationStatus.Passed, platform.validateOutput().status);
        assertEquals("portable and platform AES-CTR must encrypt identically", s, p);
    }

    @Test
    public void sha256MatchesTheStandardAndThePlatformDigest() {
        assertTrue(Sha256Kernels.selfTest());
        Sha256Kernels.Portable portable = new Sha256Kernels.Portable();
        long a = once(portable);
        assertEquals(portable.validateOutput().message, ValidationStatus.Passed, portable.validateOutput().status);
        Sha256Kernels.Platform platform = new Sha256Kernels.Platform();
        long b = once(platform);
        assertEquals(platform.validateOutput().message, ValidationStatus.Passed, platform.validateOutput().status);
        assertEquals(a, b);
    }
}
