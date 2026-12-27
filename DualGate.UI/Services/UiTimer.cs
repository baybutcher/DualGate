using Microsoft.UI.Dispatching;

namespace DualGate.Services;

/// <summary>
/// Таймер потока окна для страниц и элементов. Сам DispatcherQueueTimer держит обработчик, а через него и всю
/// страницу, даже когда остановлен: закрытые страницы оставались в памяти навсегда. Этот после Stop не держит никого.
/// </summary>
public sealed class UiTimer(TimeSpan interval, Action tick)
{
    private DispatcherQueueTimer timer;

    public bool IsRunning => timer is not null;

    public void Start()
    {
        if (timer is not null) return;
        timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        timer.Interval = interval;
        timer.Tick += OnTick;
        timer.Start();
    }

    public void Stop()
    {
        if (timer is null) return;
        timer.Stop();
        timer.Tick -= OnTick;
        timer = null;
    }

    private void OnTick(DispatcherQueueTimer sender, object args) => tick();
}
