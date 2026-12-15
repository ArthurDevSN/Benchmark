package io.github.hardwarebenchmark.java.ios;

import io.github.hardwarebenchmark.java.device.RuntimeDescription;

import org.robovm.apple.foundation.NSBundle;
import org.robovm.apple.foundation.NSObject;
import org.robovm.rt.VMVersion;

/** The Java runtime as the reports record it: RoboVM, which compiles the app ahead of time to native code. */
final class IosRuntime {
    static final String APP_VERSION = "0.1.0";

    private IosRuntime() {
    }

    static RuntimeDescription detect() {
        String architecture = IosTarget.architecture();
        long heap = Runtime.getRuntime().maxMemory();
        String collector = "Boehm GC (conservative, non-moving)"
                + (heap > 0 && heap < 1L << 40 ? ", Java heap limit " + (heap >> 20) + " MiB" : ", no Java heap limit (iOS limits the app's memory)");
        return new RuntimeDescription(appVersion(), "RoboVM " + VMVersion.VERSION + " (MobiVM, Java 8 class library)",
                IosTarget.runtimeIdentifier(), architecture, architecture, "Ahead-of-time compiled to native code (RoboVM, LLVM)",
                collector, true, null);
    }

    /** CFBundleShortVersionString of the app (robovm.properties), or the version this code was written for. */
    private static String appVersion() {
        try {
            NSObject version = NSBundle.getMainBundle().getInfoDictionaryObject("CFBundleShortVersionString");
            String text = version != null ? IosNames.blankToNull(version.toString()) : null;
            return text != null ? text : APP_VERSION;
        } catch (RuntimeException e) {
            return APP_VERSION;
        }
    }
}
