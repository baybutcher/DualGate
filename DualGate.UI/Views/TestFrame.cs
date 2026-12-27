using DS4Windows;
using DS4Windows.InputDevices;

namespace DualGate.Views;

/// <summary>Один снимок контроллера для вкладки теста.</summary>
public sealed class TestFrame
{
    public DS4Device Device { get; set; }

    /// <summary>Номер контроллера в ядре: по нему берутся настройки действующего профиля.</summary>
    public int Slot { get; set; }

    /// <summary>То, что прислал контроллер.</summary>
    public DS4State Raw { get; } = new();

    /// <summary>То же после мёртвых зон и кривых профиля.</summary>
    public DS4State Output { get; } = new();

    public DS4StateExposed Exposed { get; }

    public TestFrame() => Exposed = new DS4StateExposed(Raw);

    public double PadWidth => 1920;
    public double PadHeight => Device is DualSenseDevice ? 1080 : 943;

    /// <summary>Ось стика 0–255 в долях хода: от -1 до 1, центр — 128.</summary>
    public static double Axis(byte value) => value >= 128 ? (value - 128) / 127.0 : (value - 128) / 128.0;
}

/// <summary>Подвкладка теста.</summary>
public interface ITestTab
{
    /// <summary>Кнопка для шапки вкладки или null.</summary>
    Microsoft.UI.Xaml.FrameworkElement Action => null;

    /// <summary>Новый снимок, примерно 60 раз в секунду.</summary>
    void Show(TestFrame frame);

    /// <summary>Подвкладку закрыли или контроллер сменился.</summary>
    void Stop();
}
