using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;

namespace DualGate.Services;

/// <summary>
/// Возвращает Windows память, которая в трее не нужна. Закрыть окно недостаточно: .NET придерживает
/// освобождённую память, а библиотеки WinUI остаются в рабочем наборе, хотя уже не используются.
/// </summary>
public sealed partial class MemoryTrimmer
{
    // WinUI разбирает закрытое окно не сразу: уборка в тот же миг его ещё не застанет, а остатки доходят и позже.
    private static readonly int[] Seconds = [1, 15, 45];

    // Дальше служба с контроллером понемногу возвращает страницы в оперативную память. Их убираем снова, но уже
    // без сборки мусора: она задерживает ввод на 2–5 мс, а выгрузка страниц — меньше чем на 0,2 мс.
    private const int WatchSeconds = 60;
    private const long Limit = 50 << 20; // вместе с общими библиотеками; в диспетчере задач это около 30 МБ

    private readonly DispatcherQueueTimer timer;
    private int pass;

    public MemoryTrimmer(DispatcherQueue dispatcher)
    {
        timer = dispatcher.CreateTimer();
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            if (pass < Seconds.Length)
            {
                Trim();
                pass++;
            }
            else if (Environment.WorkingSet > Limit) Unload();
            Start();
        };
    }

    public void Schedule()
    {
        pass = 0;
        Start();
    }

    private void Start()
    {
        timer.Interval = TimeSpan.FromSeconds(pass < Seconds.Length ? Seconds[pass] : WatchSeconds);
        timer.Start();
    }

    /// <summary>Окно снова нужно — отбирать у него память нельзя.</summary>
    public void Cancel() => timer.Stop();

    /// <summary>
    /// Освобождает то, что только что отпустили, при открытом окне. Сама WinUI ждёт, пока программа вырастет на 50 МБ.
    /// </summary>
    public static void CollectUnused() => Task.Run(async () =>
    {
        for (int i = 0; i < 2; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            await Task.Delay(1000); // WinUI разбирает отпущенное в потоке окна
        }
    });

    private static void Trim()
    {
        // Первый проход находит обёртки WinUI, финализаторы их отпускают, второй проход убирает остальное.
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        Unload();
    }

    /// <summary>Страницы, нужные службе, вернутся сами при первом обращении.</summary>
    private static void Unload()
    {
        using var process = Process.GetCurrentProcess();
        EmptyWorkingSet(process.Handle);
    }

    [DllImport("psapi.dll")]
    private static extern bool EmptyWorkingSet(IntPtr process);
}
