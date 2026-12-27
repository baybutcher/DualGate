#if DEBUG
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace DualGate.Services;

/// <summary>
/// Журнал памяти отладочной сборки, %TEMP%\ds4_memory.txt: что сделали в окне и сколько памяти стало занято.
/// Файл ds4_memory.gc рядом — просьба провести полную уборку мусора: память, которая после неё осталась, — настоящая утечка.
/// </summary>
public static class MemoryLog
{
    private static readonly string LogFile = Path.Combine(Path.GetTempPath(), "ds4_memory.txt");
    private static readonly string Request = Path.Combine(Path.GetTempPath(), "ds4_memory.gc");
    private static readonly ConcurrentQueue<string> events = new();
    private static readonly List<WeakReference> tracked = [];
    private static Timer timer;
    private static double lastCommit;
    private static int busy;

    /// <summary>Программа в трее. Обход куч вернул бы в оперативную память всё, что MemoryTrimmer из неё убрал.</summary>
    public static bool InTray { get; set; }

    public static void Start()
    {
        try
        {
            File.Delete(Request);
            File.WriteAllText(LogFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}, процесс {Environment.ProcessId}, отладчик: {Debugger.IsAttached}\n");
            timer = new Timer(_ => Tick(), null, 1000, 1000);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // журнал занят второй копией программы
    }

    public static void Event(string text) => events.Enqueue(text);

    /// <summary>Следит, освободится ли объект. Сам его не держит.</summary>
    public static void Track(object target)
    {
        if (target is null) return;
        Event("показан " + target.GetType().Name);
        lock (tracked)
            if (!tracked.Any(w => ReferenceEquals(w.Target, target))) tracked.Add(new WeakReference(target));
    }

    public static void Pressed(object source)
    {
        string name = "";
        var type = source?.GetType().Name;
        for (var at = source as DependencyObject; at is not null; at = VisualTreeHelper.GetParent(at))
        {
            name = at is TextBlock text ? text.Text : AutomationProperties.GetName(at);
            if (name.Length == 0 && at is not Control) continue;
            type = at.GetType().Name;
            break;
        }
        Event($"нажато {type} «{name}»");
    }

    private static void Tick()
    {
        if (Interlocked.Exchange(ref busy, 1) == 1) return;
        try
        {
            var done = new List<string>();
            while (events.TryDequeue(out string text)) done.Add(text);
            var (working, commit) = Memory();
            if (done.Count > 0 || Math.Abs(commit - lastCommit) >= 1) Write(string.Join("; ", done));
            if (!File.Exists(Request)) return;
            File.Delete(Request);
            Write("--- до уборки");
            for (int i = 0; i < 3; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                Thread.Sleep(500); // WinUI отпускает свои объекты в потоке окна
            }
            Write("--- после уборки");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        finally
        {
            busy = 0;
        }
    }

    private static void Write(string text)
    {
        var (working, commit) = Memory();
        double change = commit - lastCommit;
        lastCommit = commit;
        var process = GetCurrentProcess();
        GetProcessHandleCount(process, out uint handles);
        string alive;
        lock (tracked)
        {
            tracked.RemoveAll(w => !w.IsAlive);
            alive = string.Join(" ", tracked.Select(w => w.Target?.GetType().Name).Where(n => n is not null).GroupBy(n => n).Select(g => $"{g.Key}={g.Count()}"));
        }
        var (used, reserved) = InTray ? (0, 0) : NativeHeaps();
        File.AppendAllText(LogFile, $"{DateTime.Now:HH:mm:ss} диспетчер {working:0} выделено {commit:0} ({change:+0.0;-0.0;0}) кучи {used:0}/{reserved:0} " +
            $".NET {GC.GetTotalMemory(false) / 1048576.0:0.0} g2={GC.CollectionCount(2)} дескр {handles} gdi {GetGuiResources(process, 0)} user {GetGuiResources(process, 1)}" +
            $" | {text} | живы: {alive}\n");
    }

    private static (double Working, double Commit) Memory()
    {
        var info = new MemoryCounters { Size = (uint)Marshal.SizeOf<MemoryCounters>() };
        GetProcessMemoryInfo(GetCurrentProcess(), ref info, info.Size);
        return (info.PrivateWorkingSet / 1048576.0, info.PrivateUsage / 1048576.0);
    }

    // Занято в кучах мало, а выделено много — дробление, а не утечка.
    private static (double Used, double Committed) NativeHeaps()
    {
        var heaps = new IntPtr[256];
        int count = Math.Min((int)GetProcessHeaps((uint)heaps.Length, heaps), heaps.Length);
        double used = 0, committed = 0;
        for (int i = 0; i < count; i++)
        {
            var summary = new HeapInfo { Size = (uint)Marshal.SizeOf<HeapInfo>() };
            if (!HeapSummary(heaps[i], 0, ref summary)) continue;
            used += summary.Allocated / 1048576.0;
            committed += summary.Committed / 1048576.0;
        }
        return (used, committed);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryCounters
    {
        public uint Size, PageFaults;
        public nuint PeakWorkingSet, WorkingSet, PeakPaged, Paged, PeakNonPaged, NonPaged, Pagefile, PeakPagefile, PrivateUsage, PrivateWorkingSet;
        public ulong SharedCommit;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HeapInfo
    {
        public uint Size;
        public nuint Allocated, Committed, Reserved, MaxReserve;
    }

    [DllImport("psapi.dll")]
    private static extern bool GetProcessMemoryInfo(IntPtr process, ref MemoryCounters info, uint size);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll")]
    private static extern bool GetProcessHandleCount(IntPtr process, out uint count);

    [DllImport("kernel32.dll")]
    private static extern uint GetProcessHeaps(uint count, [Out] IntPtr[] heaps);

    [DllImport("kernel32.dll")]
    private static extern bool HeapSummary(IntPtr heap, uint flags, ref HeapInfo info);

    [DllImport("user32.dll")]
    private static extern uint GetGuiResources(IntPtr process, uint kind);
}
#endif
