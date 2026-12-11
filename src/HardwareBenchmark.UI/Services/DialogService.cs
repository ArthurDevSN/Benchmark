using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace HardwareBenchmark.UI.Services;

/// <summary>
/// Modal messages shown as an overlay inside the main view (works the same on desktop and mobile, and does not take
/// the focus away from the window, which would stop a running stress test). Requests are queued.
/// </summary>
public sealed partial class DialogService : ObservableObject
{
    private readonly Queue<DialogViewModel> _pending = new();

    [ObservableProperty]
    public partial DialogViewModel? Current { get; private set; }

    public Task<bool> ConfirmAsync(string title, string message, string confirmText, string cancelText, bool destructive = false) =>
        Show(new DialogViewModel(this, title, message, confirmText, cancelText, destructive));

    public Task AlertAsync(string title, string message, string closeText) =>
        Show(new DialogViewModel(this, title, message, closeText, null, false));

    internal void Close(DialogViewModel dialog)
    {
        if (!ReferenceEquals(dialog, Current))
        {
            return;
        }

        Current = _pending.TryDequeue(out var next) ? next : null;
    }

    private Task<bool> Show(DialogViewModel dialog)
    {
        if (Current is null)
        {
            Current = dialog;
        }
        else
        {
            _pending.Enqueue(dialog);
        }

        return dialog.Result;
    }
}

public sealed partial class DialogViewModel : ObservableObject
{
    private readonly DialogService _owner;
    private readonly TaskCompletionSource<bool> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal DialogViewModel(DialogService owner, string title, string message, string confirmText, string? cancelText, bool destructive)
    {
        _owner = owner;
        Title = title;
        Message = message;
        ConfirmText = confirmText;
        CancelText = cancelText;
        IsDestructive = destructive;
    }

    public string Title { get; }

    public string Message { get; }

    public string ConfirmText { get; }

    /// <summary>Null for a message with a single button.</summary>
    public string? CancelText { get; }

    public bool HasCancel => CancelText is not null;

    public bool IsDestructive { get; }

    internal Task<bool> Result => _result.Task;

    [RelayCommand]
    private void Confirm() => Complete(true);

    [RelayCommand]
    private void Cancel() => Complete(false);

    private void Complete(bool value)
    {
        if (_result.TrySetResult(value))
        {
            _owner.Close(this);
        }
    }
}
