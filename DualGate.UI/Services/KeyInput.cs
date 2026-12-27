using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace DualGate.Services;

internal static class KeyInput
{
    /// <summary>Нажатие пришло от геймпада (в том числе от нашего же виртуального), а не с клавиатуры.</summary>
    public static bool IsGamepad(VirtualKey key) => key is >= VirtualKey.GamepadA and <= VirtualKey.GamepadRightThumbstickLeft;

    /// <summary>
    /// Виртуальный код клавиши, как его хранит ядро: левые и правые Shift, Ctrl и Alt различаются. 0 — не клавиатура.
    /// </summary>
    public static int Code(KeyRoutedEventArgs e)
    {
        const uint rightShift = 0x36;
        bool extended = e.KeyStatus.IsExtendedKey;
        return e.Key switch
        {
            _ when IsGamepad(e.Key) => 0,
            VirtualKey.Shift => e.KeyStatus.ScanCode == rightShift ? 0xA1 : 0xA0,
            VirtualKey.Control => extended ? 0xA3 : 0xA2,
            VirtualKey.Menu => extended ? 0xA5 : 0xA4,
            _ => (int)e.Key is > 0 and < 0xFF and var code ? code : 0,
        };
    }
}
