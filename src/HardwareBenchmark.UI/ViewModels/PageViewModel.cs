using CommunityToolkit.Mvvm.ComponentModel;

namespace HardwareBenchmark.UI.ViewModels;

/// <summary>Base of the screens shown by the shell.</summary>
public abstract class PageViewModel : ObservableObject
{
    /// <summary>Called each time the page is shown. <paramref name="parameter"/> comes from the navigation request.</summary>
    public virtual void OnNavigatedTo(object? parameter)
    {
    }

    /// <summary>Called when another page replaces this one (release sensors, stop timers...).</summary>
    public virtual void OnNavigatedFrom()
    {
    }
}
