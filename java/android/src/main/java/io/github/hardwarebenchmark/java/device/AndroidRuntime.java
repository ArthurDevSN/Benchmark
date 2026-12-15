package io.github.hardwarebenchmark.java.device;

import android.content.Context;
import android.content.pm.ApplicationInfo;
import android.content.pm.PackageInfo;
import android.content.pm.PackageManager;
import android.os.Build;
import android.os.Debug;

/** The Android Runtime (ART) as this app runs on it. */
public final class AndroidRuntime {
    private AndroidRuntime() {
    }

    public static RuntimeDescription detect(Context context) {
        String version = "0.0.0";
        try {
            PackageInfo info = context.getPackageManager().getPackageInfo(context.getPackageName(), 0);
            if (info.versionName != null) {
                version = info.versionName;
            }
        } catch (PackageManager.NameNotFoundException ignored) {
            // keep the placeholder
        }
        boolean debuggable = (context.getApplicationInfo().flags & ApplicationInfo.FLAG_DEBUGGABLE) != 0;
        String process = AndroidHardware.processArchitecture();
        String vm = System.getProperty("java.vm.version", "?");
        String framework = "Android Runtime (ART) " + vm + ", Android " + Build.VERSION.RELEASE + " (API " + Build.VERSION.SDK_INT + ")";
        String codeGeneration = debuggable
                ? "ART, debuggable app (JIT with reduced optimizations)"
                : "ART (interpreter + JIT, profile-guided AOT by dex2oat)";
        long heapMiB = Runtime.getRuntime().maxMemory() >> 20;
        return new RuntimeDescription(version, framework, "android-" + process.toLowerCase(java.util.Locale.ROOT),
                AndroidHardware.osArchitecture(), process, codeGeneration, "ART concurrent GC, Java heap limit " + heapMiB + " MiB", !debuggable,
                "This is a debuggable (Debug) build of the app: ART runs it with reduced optimizations, results are not representative.");
    }

    public static boolean debuggerAttached() {
        return Debug.isDebuggerConnected();
    }
}
