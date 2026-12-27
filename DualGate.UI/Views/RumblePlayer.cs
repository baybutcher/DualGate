using System.Diagnostics;
using DS4Windows;

namespace DualGate.Views;

/// <summary>
/// Вибрация для теста: рисунок по времени или постоянная сила. Усиление из профиля не применяется.
/// Работает от кадров вкладки, поэтому <see cref="Show"/> надо вызывать на каждом.
/// </summary>
internal sealed class RumblePlayer
{
    // Команду повторяем: иначе её остановит настройка «Останавливать вибрацию через» или перебьёт игра.
    private const int RepeatMs = 400;

    private readonly Stopwatch time = new(), sent = new();
    private Func<double, (double Heavy, double Light)> pattern;
    private double seconds;
    private (byte Heavy, byte Light) power;
    private DS4Device device;

    public bool IsPlaying => pattern is not null;

    /// <summary>Рисунок доигран до конца (не остановлен).</summary>
    public event Action Finished;

    /// <param name="pattern">Сила сильного и слабого мотора (0–1) в момент времени (секунды).</param>
    public void Play(Func<double, (double Heavy, double Light)> pattern, double seconds)
    {
        (this.pattern, this.seconds) = (pattern, seconds);
        time.Restart();
    }

    public void Show(DS4Device current)
    {
        device = current;
        if (pattern is null) return;
        double now = time.Elapsed.TotalSeconds;
        if (now < seconds)
        {
            var (heavy, light) = pattern(now);
            Set(heavy, light);
            return;
        }
        Stop();
        Finished?.Invoke();
    }

    /// <summary>Держит заданную силу, пока её не сменят.</summary>
    public void Set(double heavy, double light)
    {
        (byte, byte) next = ((byte)(Math.Clamp(heavy, 0, 1) * 255), (byte)(Math.Clamp(light, 0, 1) * 255));
        bool repeat = next != (0, 0) && sent.ElapsedMilliseconds >= RepeatMs;
        if (next == power && !repeat) return;
        power = next;
        sent.Restart();
        device?.setRumble(power.Light, power.Heavy);
    }

    /// <summary>Останавливает свою вибрацию. Чужую (от игры) не трогает.</summary>
    public void Stop()
    {
        pattern = null;
        Set(0, 0);
    }
}
