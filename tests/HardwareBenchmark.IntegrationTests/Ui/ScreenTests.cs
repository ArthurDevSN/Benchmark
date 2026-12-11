using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using HardwareBenchmark.Application.Settings;
using HardwareBenchmark.UI.Localization;
using HardwareBenchmark.UI.Services;
using HardwareBenchmark.UI.ViewModels;
using HardwareBenchmark.UI.Views;
using Microsoft.Extensions.DependencyInjection;

namespace HardwareBenchmark.IntegrationTests.Ui;

/// <summary>Every screen of the application opens, finds its view and renders, in both layouts, languages and themes.</summary>
public sealed class ScreenTests
{
    private static MainViewModel Main => HeadlessApp.Services.GetRequiredService<MainViewModel>();

    private static MainWindow Open(double width, double height)
    {
        var window = new MainWindow { DataContext = Main, Width = width, Height = height };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    /// <summary>The control that presents the current page: a real view, not the locator's fallback text.</summary>
    private static Control PageView(Window window, PageViewModel page) =>
        window.GetVisualDescendants().OfType<UserControl>().FirstOrDefault(c => ReferenceEquals(c.DataContext, page))
        ?? throw new InvalidOperationException($"No view presents {page.GetType().Name}.");

    [AvaloniaFact]
    public void EveryScreen_OpensFindsItsViewAndRenders()
    {
        var window = Open(1280, 800);
        try
        {
            Assert.Equal(12, Main.NavItems.Count);
            foreach (var item in Main.NavItems)
            {
                Main.SelectedNavItem = item;
                Dispatcher.UIThread.RunJobs();

                var page = Main.CurrentPage;
                Assert.NotNull(page);
                var view = PageView(window, page);
                Assert.True(view.IsVisible, item.Key.ToString());
                using var frame = window.CaptureRenderedFrame();
                Assert.NotNull(frame);
                Assert.Equal(Tr.T($"nav.{item.Key}"), Main.PageTitle);
            }
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void NarrowWindows_UseTheCompactLayout()
    {
        var wide = Open(1280, 800);
        Assert.False(Main.IsNarrow);
        wide.Close();

        var narrow = Open(420, 800);
        try
        {
            Assert.True(Main.IsNarrow);
            Assert.NotNull(narrow.CaptureRenderedFrame());
        }
        finally
        {
            narrow.Close();
        }
    }

    [AvaloniaFact]
    public void LanguageAndTheme_ApplyImmediately()
    {
        var settings = HeadlessApp.Services.GetRequiredService<SettingsService>();
        var window = Open(1280, 800);
        try
        {
            settings.Update(s => s with { Language = "pt-BR", Theme = AppTheme.Dark });
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Painel", Main.NavItems[0].Title);
            Assert.Equal(ThemeVariant.Dark, Avalonia.Application.Current!.ActualThemeVariant);
            Assert.NotNull(window.CaptureRenderedFrame());

            settings.Update(s => s with { Language = "en", Theme = AppTheme.Light });
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Dashboard", Main.NavItems[0].Title);
            Assert.Equal(ThemeVariant.Light, Avalonia.Application.Current!.ActualThemeVariant);
        }
        finally
        {
            settings.Update(s => s with { Language = "en", Theme = AppTheme.System });
            window.Close();
        }
    }
}
