using System.Windows;
using System.Windows.Threading;
using CANPeriodAnalyzer.ViewModels.Services;

namespace CANPeriodAnalyzer.WpfApp.Services;

/// <summary>用 WPF Dispatcher 实现 UI 线程抽象。</summary>
public sealed class WpfUiDispatcher : IUiDispatcher
{
    private readonly Dispatcher _dispatcher;

    public WpfUiDispatcher(Dispatcher dispatcher) => _dispatcher = dispatcher;

    public bool IsCurrentThread => _dispatcher.CheckAccess();

    public void Invoke(Action action)
    {
        if (_dispatcher.CheckAccess())
        {
            action();
            return;
        }

        _dispatcher.Invoke(action);
    }

    public void Post(Action action)
    {
        if (_dispatcher.CheckAccess())
        {
            action();
            return;
        }

        _dispatcher.BeginInvoke(action, DispatcherPriority.Normal);
    }
}
