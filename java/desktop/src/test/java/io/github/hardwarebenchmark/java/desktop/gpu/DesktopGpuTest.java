package io.github.hardwarebenchmark.java.desktop.gpu;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertNotNull;
import static org.junit.Assert.assertTrue;
import static org.junit.Assume.assumeTrue;

import io.github.hardwarebenchmark.java.desktop.platform.HostOs;
import io.github.hardwarebenchmark.java.gpu.GpuApi;
import io.github.hardwarebenchmark.java.gpu.GpuProbe;

import org.junit.BeforeClass;
import org.junit.Test;

/**
 * Opens real contexts where the machine has OpenGL (Mesa's llvmpipe on a Linux build machine without a GPU, through
 * the EGL surfaceless platform or the software device). Skipped where no context can be created.
 */
public class DesktopGpuTest {
    @BeforeClass
    public static void install() {
        DesktopGpu.install();
    }

    @Test
    public void probesOpenGlThroughTheNativeApi() {
        GpuProbe.Result probe = GpuProbe.probe(GpuApi.OpenGL);
        System.out.println("OpenGL probe: " + (probe.info != null ? probe.info.versionLabel() + " / " + probe.info.renderer + " / "
                + probe.info.platform : probe.error) + " " + probe.diagnostics);
        assumeTrue("no OpenGL here: " + probe.error, probe.isAvailable());
        assertEquals(GpuApi.OpenGL, probe.info.api);
        assertTrue(probe.info.meetsBaseline());
        assertNotNull(probe.info.renderer);
        if (HostOs.current() == HostOs.LINUX) {
            assertTrue(probe.info.platform, probe.info.platform.startsWith("EGL"));
        }
    }

    @Test
    public void probesOpenGlEsThroughEglOnLinux() {
        assumeTrue(HostOs.current() == HostOs.LINUX);
        GpuProbe.Result probe = GpuProbe.probe(GpuApi.OpenGLES);
        System.out.println("OpenGL ES probe: " + (probe.info != null ? probe.info.versionLabel() + " / " + probe.info.renderer + " / "
                + probe.info.platform : probe.error) + " " + probe.diagnostics);
        assumeTrue("no OpenGL ES here: " + probe.error, probe.isAvailable());
        assertEquals(GpuApi.OpenGLES, probe.info.api);
        assertTrue(probe.info.versionLabel(), probe.info.versionLabel().startsWith("OpenGL ES 3."));
    }

    @Test
    public void automaticChoicePrefersOpenGl() {
        GpuProbe.Result probe = GpuProbe.probe();
        assumeTrue(probe.isAvailable());
        assertEquals(GpuApi.OpenGL, probe.info.api);
    }
}
