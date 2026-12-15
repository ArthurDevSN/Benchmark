package io.github.hardwarebenchmark.java.gpu;

import java.util.Locale;

/** Names of OpenGL and EGL status values in messages (the .NET engine prints the enum member names). */
public final class GlNames {
    private GlNames() {
    }

    public static String of(int value) {
        switch (value) {
            case 0x0000: return "NoError";
            case 0x0500: return "InvalidEnum";
            case 0x0501: return "InvalidValue";
            case 0x0502: return "InvalidOperation";
            case 0x0503: return "StackOverflow";
            case 0x0504: return "StackUnderflow";
            case 0x0505: return "OutOfMemory";
            case 0x0506: return "InvalidFramebufferOperation";
            case 0x0507: return "ContextLost";
            case 0x8CD5: return "FramebufferComplete";
            case 0x8CD6: return "FramebufferIncompleteAttachment";
            case 0x8CD7: return "FramebufferIncompleteMissingAttachment";
            case 0x8CD9: return "FramebufferIncompleteDimensions";
            case 0x8CDD: return "FramebufferUnsupported";
            case 0x8D56: return "FramebufferIncompleteMultisample";
            case 0x8219: return "FramebufferUndefined";
            case 0x911A: return "AlreadySignaled";
            case 0x911B: return "TimeoutExpired";
            case 0x911C: return "ConditionSatisfied";
            case 0x911D: return "WaitFailed";
            default: return hex4(value);
        }
    }

    static String hex4(int value) {
        return String.format(Locale.ROOT, "0x%04X", value);
    }

    /** EGL error names, for the platforms that open contexts through EGL. */
    public static String egl(int code) {
        switch (code) {
            case 0x3000: return "EGL_SUCCESS";
            case 0x3001: return "EGL_NOT_INITIALIZED";
            case 0x3002: return "EGL_BAD_ACCESS";
            case 0x3003: return "EGL_BAD_ALLOC";
            case 0x3004: return "EGL_BAD_ATTRIBUTE";
            case 0x3005: return "EGL_BAD_CONFIG";
            case 0x3006: return "EGL_BAD_CONTEXT";
            case 0x3007: return "EGL_BAD_CURRENT_SURFACE";
            case 0x3008: return "EGL_BAD_DISPLAY";
            case 0x3009: return "EGL_BAD_MATCH";
            case 0x300A: return "EGL_BAD_NATIVE_PIXMAP";
            case 0x300B: return "EGL_BAD_NATIVE_WINDOW";
            case 0x300C: return "EGL_BAD_PARAMETER";
            case 0x300D: return "EGL_BAD_SURFACE";
            case 0x300E: return "EGL_CONTEXT_LOST";
            default: return hex4(code);
        }
    }
}
