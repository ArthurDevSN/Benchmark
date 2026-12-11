using Avalonia.Controls;
using Avalonia.Input;
using HardwareBenchmark.UI.ViewModels;

namespace HardwareBenchmark.UI.Views;

public partial class HistoryView : UserControl
{
    public HistoryView()
    {
        InitializeComponent();

        // Double-click or Enter opens the run (the button at the end of each row does the same on touch screens).
        RunList.DoubleTapped += (_, _) => OpenSelected();
        RunList.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                OpenSelected();
                e.Handled = true;
            }
        };
    }

    private void OpenSelected()
    {
        if (DataContext is HistoryViewModel vm && RunList.SelectedItem is RunRowViewModel run)
        {
            vm.OpenCommand.Execute(run);
        }
    }
}
