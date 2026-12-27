using DS4Windows;

namespace DualGate.Services;

/// <summary>
/// Пока идёт запись с контроллера, ядро не выполняет ни особых действий, ни назначений профиля, а PS не уходит в систему.
/// После записи блокировка держится, пока не отпустят все кнопки: иначе ещё зажатое сочетание тут же сработало бы
/// (PS + Options отключает контроллер).
/// </summary>
public static class InputLock
{
    private const int ClearTicks = 8; // столько проверок подряд без нажатий: ядро ещё сглаживает дребезг

    private static readonly UiTimer timer = new(TimeSpan.FromMilliseconds(15), Read);
    private static int clear;

    public static void Take()
    {
        timer.Stop();
        Set(true);
    }

    public static void Release()
    {
        clear = 0;
        timer.Start();
    }

    private static void Set(bool on)
    {
        Host.Hub.recordingMacro = on;
        ControlService.BlockPSButton = on; // иначе PS откроет панель игр
    }

    private static void Read()
    {
        clear = PadRecorder.AnyPressed() ? 0 : clear + 1;
        if (clear < ClearTicks) return;
        timer.Stop();
        Set(false);
    }
}
