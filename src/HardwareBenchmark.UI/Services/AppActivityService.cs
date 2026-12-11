namespace HardwareBenchmark.UI.Services;

/// <summary>
/// Activation state of the application, reported by the platform head (window focus on desktop, background and
/// foreground on mobile). A running stress test stops when the application becomes inactive.
/// </summary>
public sealed class AppActivityService
{
    public bool IsActive { get; private set; } = true;

    public event EventHandler<AppDeactivation>? Deactivated;

    public event EventHandler? Activated;

    public void ReportDeactivated(AppDeactivation reason)
    {
        IsActive = false;
        Deactivated?.Invoke(this, reason);
    }

    public void ReportActivated()
    {
        IsActive = true;
        Activated?.Invoke(this, EventArgs.Empty);
    }
}

public enum AppDeactivation
{
    /// <summary>Another window took the focus (desktop).</summary>
    FocusLost,

    /// <summary>The window was minimized (desktop).</summary>
    Minimized,

    /// <summary>The application went to the background or the system is suspending (mobile, macOS).</summary>
    Background,
}
