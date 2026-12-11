using Avalonia.Controls;
using Avalonia.Controls.Templates;
using HardwareBenchmark.UI.ViewModels;
using HardwareBenchmark.UI.Views;

namespace HardwareBenchmark.UI;

/// <summary>
/// Builds the view of a page or of a composite view model. The table is explicit (no reflection), so it is safe for
/// trimmed and ahead-of-time compiled builds (iOS, Android).
/// </summary>
public sealed class ViewLocator : IDataTemplate
{
    private static readonly Dictionary<Type, Func<Control>> Views = new()
    {
        [typeof(DashboardViewModel)] = () => new DashboardView(),
        [typeof(SystemInfoViewModel)] = () => new SystemInfoView(),
        [typeof(CpuPageViewModel)] = () => new BenchmarkPageView(),
        [typeof(GpuPageViewModel)] = () => new BenchmarkPageView(),
        [typeof(MemoryPageViewModel)] = () => new BenchmarkPageView(),
        [typeof(StoragePageViewModel)] = () => new BenchmarkPageView(),
        [typeof(StressViewModel)] = () => new StressView(),
        [typeof(MonitoringViewModel)] = () => new MonitoringView(),
        [typeof(HistoryViewModel)] = () => new HistoryView(),
        [typeof(ComparisonViewModel)] = () => new ComparisonView(),
        [typeof(SettingsViewModel)] = () => new SettingsView(),
        [typeof(AboutViewModel)] = () => new AboutView(),
        [typeof(RunDetailViewModel)] = () => new RunDetailView(),
        [typeof(RunResultsViewModel)] = () => new RunResultsView(),
        [typeof(TestRowViewModel)] = () => new TestRowView(),
        [typeof(StressOutcomeViewModel)] = () => new StressOutcomeView(),
    };

    public Control? Build(object? param) =>
        param is not null && Views.TryGetValue(param.GetType(), out var create)
            ? create()
            : new TextBlock { Text = param?.GetType().Name };

    public bool Match(object? data) => data is not null && Views.ContainsKey(data.GetType());
}
