namespace CANPeriodAnalyzer.ViewModels.Services;

/// <summary>
/// UI 线程抽象：ObservableCollections 的同步视图必须在 UI 线程创建。
/// WPF 侧用 Dispatcher 实现，单元测试用同步实现。
/// </summary>
public interface IUiDispatcher
{
    bool IsCurrentThread { get; }

    /// <summary>在当前（或 UI）线程同步执行。</summary>
    void Invoke(Action action);

    /// <summary>把操作投递到 UI 线程（不等待）。</summary>
    void Post(Action action);
}
