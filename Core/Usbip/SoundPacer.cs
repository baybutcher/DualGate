using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace DS4Windows.Usbip;

/// <summary>
/// Отвечает на звуковые пакеты в темпе настоящего USB — один в миллисекунду: Windows отмеряет по ответам время.
/// По мотивам IsoPacer из ZerkSense5 (MIT).
/// </summary>
internal sealed class SoundPacer : IDisposable
{
    private const int MaxLagMs = 20;
    private static readonly long Millisecond = Stopwatch.Frequency / 1000;

    private readonly PriorityQueue<Action, long> queue = new();
    private readonly Dictionary<int, long> streams = [];
    private readonly AutoResetEvent wake = new(false);
    private Thread thread;
    private volatile bool stop;

    public static uint Frame => (uint)(Stopwatch.GetTimestamp() / Millisecond) & 0x7FF;

    /// <param name="stream">Пакеты одного потока идут друг за другом.</param>
    public void Add(int stream, int packets, Action done)
    {
        long now = Stopwatch.GetTimestamp();
        lock (queue)
        {
            if (stop) return;
            long start = streams.GetValueOrDefault(stream);
            if (start < now - MaxLagMs * Millisecond) start = now;
            long due = streams[stream] = start + packets * Millisecond;
            queue.Enqueue(done, due);
            // Геймпад без звука в игре поток не заводит.
            if (thread is null)
            {
                thread = new Thread(Run) { IsBackground = true, Name = "USB/IP sound", Priority = ThreadPriority.Highest };
                thread.Start();
            }
        }
        wake.Set();
    }

    private void Run()
    {
        using var timer = new PreciseTimer();
        while (!stop)
        {
            Action done = null;
            long due = 0;
            lock (queue)
            {
                if (queue.TryPeek(out _, out due) && due <= Stopwatch.GetTimestamp()) done = queue.Dequeue();
                else if (queue.Count == 0) due = 0;
            }
            if (done is not null) done();
            else if (due == 0) wake.WaitOne();
            // Не дольше миллисекунды: пакет второго потока может подойти раньше.
            else timer.WaitUntil(Math.Min(due, Stopwatch.GetTimestamp() + Millisecond));
        }
    }

    public void Dispose()
    {
        lock (queue) stop = true;
        wake.Set();
    }
}
