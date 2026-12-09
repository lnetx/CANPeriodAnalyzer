using System.Windows;
using CANPeriodAnalyzer.Core.Config;
using CANPeriodAnalyzer.ViewModels;
using CANPeriodAnalyzer.ViewModels.Services;
using CANPeriodAnalyzer.WpfApp.Services;
using CANPeriodAnalyzer.WpfApp.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace CANPeriodAnalyzer.WpfApp;

public partial class App : Application
{
    private IHost? _host;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _host = Host.CreateDefaultBuilder()
            .ConfigureServices(services =>
            {
                services.AddSingleton<ConfigService>(_ => new ConfigService());
                services.AddSingleton<IDialogService, WpfDialogService>();
                services.AddSingleton<IUiDispatcher>(_ => new WpfUiDispatcher(Dispatcher));
                services.AddSingleton<MainViewModel>();
                services.AddSingleton<MainWindow>();
            })
            .Build();

        // 在 UI 线程创建 VM：ObservableCollections 的同步视图依赖此线程
        var window = _host.Services.GetRequiredService<MainWindow>();
        MainWindow = window;
        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _host?.Dispose();
        base.OnExit(e);
    }
}
