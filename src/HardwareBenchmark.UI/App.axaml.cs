using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using HardwareBenchmark.Application.Settings;
using HardwareBenchmark.UI.Localization;
using HardwareBenchmark.UI.Services;
using HardwareBenchmark.UI.ViewModels;
using HardwareBenchmark.UI.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace HardwareBenchmark.UI;

/// <summary>
/// Application shared by the desktop and mobile heads. The head builds the service provider (platform, engines,
/// storage, <see cref="UiServiceCollectionExtensions.AddHardwareBenchmarkUi"/>) and passes it here.
/// </summary>
public partial class App : Avalonia.Application
{
    private readonly IServiceProvider _services;
    private readonly ILogger _logger;
    private MainViewModel? _main;
    private TopLevel? _topLevel;
    private IDisposable? _sleepInhibition;
    private bool _inhibiting;
    private Window? _window;
    private bool _closeWhenStopped;

    public App(IServiceProvider services)
    {
        _services = services;
        _logger = (ILogger?)services.GetService<ILogger<App>>() ?? NullLogger.Instance;
    }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        var settings = _services.GetRequiredService<SettingsService>();
        ApplySettings(settings.Current);
        settings.Changed += (_, _) => ApplySettings(settings.Current);

        var main = _main = _services.GetRequiredService<MainViewModel>();
        var activity = _services.GetRequiredService<AppActivityService>();
        switch (ApplicationLifetime)
        {
            case IClassicDesktopStyleApplicationLifetime desktop:
                var window = new MainWindow { DataContext = main };
                Attach(window);
                window.Activated += (_, _) => activity.ReportActivated();
                window.Deactivated += (_, _) => activity.ReportDeactivated(window.WindowState == WindowState.Minimized ? AppDeactivation.Minimized : AppDeactivation.FocusLost);
                window.PropertyChanged += (_, e) =>
                {
                    if (e.Property == Window.WindowStateProperty && window.WindowState == WindowState.Minimized)
                    {
                        activity.ReportDeactivated(AppDeactivation.Minimized);
                    }
                };
                window.Closing += OnWindowClosing;
                _window = window;
                desktop.MainWindow = window;
                break;
            case IActivityApplicationLifetime mobile:
                mobile.MainViewFactory = () => CreateMainView(main);
                break;
            case ISingleViewApplicationLifetime single:
                single.MainView = CreateMainView(main);
                break;
        }

        // Mobile and macOS: going to the background (or the system suspending) stops a running stress test.
        if (this.TryGetFeature<IActivatableLifetime>() is { } lifetime)
        {
            lifetime.Activated += (_, e) =>
            {
                if (e.Kind == ActivationKind.Background)
                {
                    activity.ReportActivated();
                }
            };
            lifetime.Deactivated += (_, e) =>
            {
                if (e.Kind == ActivationKind.Background)
                {
                    activity.ReportDeactivated(AppDeactivation.Background);
                }
            };
        }

        main.Session.PropertyChanged += OnActivityChanged;
        main.Stress.PropertyChanged += OnActivityChanged;
        main.Start();
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// Closing the window while a measurement runs first stops it, so that its workers end and the storage test deletes
    /// its temporary files; the window closes once the run has stopped.
    /// </summary>
    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_main is not { } main || !(main.Session.IsRunning || main.Stress.IsRunning))
        {
            return;
        }

        e.Cancel = true;
        if (_closeWhenStopped)
        {
            return;
        }

        _closeWhenStopped = true;
        _logger.LogInformation("Window closing during a measurement: stopping it first");
        main.Session.Cancel();
        if (main.Stress.StopCommand.CanExecute(null))
        {
            main.Stress.StopCommand.Execute(null);
        }
    }

    private MainView CreateMainView(MainViewModel main)
    {
        var view = new MainView { DataContext = main };
        view.AttachedToVisualTree += (_, _) => Attach(TopLevel.GetTopLevel(view));
        return view;
    }

    /// <summary>Connects the services that need the window (file pickers, launcher, back button, sleep inhibition).</summary>
    private void Attach(TopLevel? topLevel)
    {
        if (topLevel is null || ReferenceEquals(topLevel, _topLevel))
        {
            return;
        }

        _topLevel = topLevel;
        _services.GetRequiredService<FileService>().Attach(topLevel);
        topLevel.BackRequested += OnBackRequested;
    }

    private void OnBackRequested(object? sender, RoutedEventArgs e)
    {
        if (_main is { CanGoBack: true } main)
        {
            main.GoBackCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void ApplySettings(AppSettings settings)
    {
        RequestedThemeVariant = settings.Theme switch
        {
            AppTheme.Light => ThemeVariant.Light,
            AppTheme.Dark => ThemeVariant.Dark,
            _ => ThemeVariant.Default,
        };
        Tr.Instance.SetLanguage(settings.Language);
    }

    /// <summary>
    /// Keeps the system awake while a benchmark or stress test runs (a suspension would invalidate the measurement).
    /// The screen saver and the user's power settings stay in charge otherwise.
    /// </summary>
    private async void OnActivityChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(BenchmarkSession.IsRunning) || _main is not { } main)
        {
            return;
        }

        var running = main.Session.IsRunning || main.Stress.IsRunning;
        if (running && !_inhibiting && _topLevel is { } topLevel)
        {
            _inhibiting = true;
            try
            {
                var inhibition = await topLevel.RequestPlatformInhibition(PlatformInhibitionType.AppSleep, "HardwareBenchmark is measuring");
                if (_inhibiting)
                {
                    _sleepInhibition = inhibition;
                }
                else
                {
                    inhibition.Dispose();
                }
            }
            catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or PlatformNotSupportedException)
            {
                _logger.LogInformation("Sleep inhibition not available: {Message}", ex.Message);
            }
        }
        else if (!running && _inhibiting)
        {
            _inhibiting = false;
            _sleepInhibition?.Dispose();
            _sleepInhibition = null;
        }

        if (!running && _closeWhenStopped)
        {
            _closeWhenStopped = false;
            _window?.Close();
        }
    }
}
