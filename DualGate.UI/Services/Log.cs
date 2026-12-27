using System.Collections.ObjectModel;
using DS4Windows;
using Microsoft.UI.Dispatching;

namespace DualGate.Services;

public sealed record LogEntry(DateTime Time, string Message, bool Warning)
{
    public string TimeText => Time.ToString("G", Loc.Culture);
    public override string ToString() => $"{Time:yyyy-MM-dd HH:mm:ss}  {Message}";
}

/// <summary>Журнал на вкладке «Журнал». Добавлять можно из любого потока, коллекция меняется в UI-потоке.</summary>
public static class Log
{
    private const int MaxItems = 2000;
    private static DispatcherQueue ui;

    public static ObservableCollection<LogEntry> Items { get; } = [];

    public static void Initialize(DispatcherQueue dispatcher) => ui = dispatcher;

    /// <summary>Подписка на сообщения службы и ядра.</summary>
    public static void Attach(ControlService service)
    {
        service.Debug += OnMessage;
        AppLogger.GuiLog += OnMessage;
    }

    public static void Add(string message, bool warning = false) => Post(new LogEntry(DateTime.Now, message, warning));

    private static void OnMessage(object sender, DebugEventArgs e) => Post(new LogEntry(e.Time, e.Data, e.Warning));

    private static void Post(LogEntry entry)
    {
        if (ui is null || ui.HasThreadAccess) Append(entry);
        else ui.TryEnqueue(() => Append(entry));
    }

    private static void Append(LogEntry entry)
    {
        if (Items.Count >= MaxItems) Items.RemoveAt(0);
        Items.Add(entry);
    }
}