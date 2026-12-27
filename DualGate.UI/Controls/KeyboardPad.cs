using DualGate.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace DualGate.Controls;

/// <summary>Экранная клавиатура для выбора клавиши. Код клавиши — виртуальный код Windows.</summary>
public sealed partial class KeyboardPad : UserControl
{
    private const double Unit = 40, Gap = 4, BlockGap = 14;
    private const double TopHeight = 28; // верхний ряд ниже остальных

    private readonly Canvas canvas = new();
    private readonly List<(int Code, Button Button)> buttons = []; // Enter на клавиатуре два
    private readonly Action<int> pick;

    public KeyboardPad(Action<int> pick)
    {
        this.pick = pick;

        Row(0, 0, [(0x1B, 1.5, "Esc"), .. Enumerable.Range(1, 12).Select(i => (0x6F + i, 1.125, $"F{i}"))]);
        Row(0, 1, (0xC0, 1, "`"), (0x31, 1, "1"), (0x32, 1, "2"), (0x33, 1, "3"), (0x34, 1, "4"), (0x35, 1, "5"), (0x36, 1, "6"),
            (0x37, 1, "7"), (0x38, 1, "8"), (0x39, 1, "9"), (0x30, 1, "0"), (0xBD, 1, "-"), (0xBB, 1, "="), (0x08, 2, "Backspace"));
        Row(0, 2, [(0x09, 1.5, "Tab"), .. Letters("QWERTYUIOP"), (0xDB, 1, "["), (0xDD, 1, "]"), (0xDC, 1.5, "\\")]);
        Row(0, 3, [(0x14, 1.75, "Caps"), .. Letters("ASDFGHJKL"), (0xBA, 1, ";"), (0xDE, 1, "'"), (0x0D, 2.25, "Enter")]);
        Row(0, 4, [(0x10, 2.25, "Shift"), .. Letters("ZXCVBNM"), (0xBC, 1, ","), (0xBE, 1, "."), (0xBF, 1, "/"), (0xA1, 2.75, "Shift")]);
        Row(0, 5, (0xA2, 1.5, "Ctrl"), (0x5B, 1.5, "Win"), (0x12, 1.5, "Alt"), (0x20, 6, "Space"), (0xA5, 1.5, "Alt"), (0x5C, 1.5, "Win"), (0xA3, 1.5, "Ctrl"));

        const double nav = 15;
        Row(nav, 0, (0x2C, 1, "PrtSc"), (0x91, 1, "ScrLk"), (0x13, 1, "Pause"));
        Row(nav, 1, (0x2D, 1, "Ins"), (0x24, 1, "Home"), (0x21, 1, "PgUp"));
        Row(nav, 2, (0x2E, 1, "Del"), (0x23, 1, "End"), (0x22, 1, "PgDn"));
        Key(0x26, nav + 1, 4, 1, "↑");
        Row(nav, 5, (0x25, 1, "←"), (0x28, 1, "↓"), (0x27, 1, "→"));

        const double num = 18;
        Row(num, 0, (0xB1, 1, "\uE892"), (0xB2, 1, "\uE71A"), (0xB3, 1, "\uE768"), (0xB0, 1, "\uE893"));
        Row(num, 1, (0x90, 1, "Num"), (0x6F, 1, "/"), (0x6A, 1, "*"), (0x6D, 1, "-"));
        Row(num, 2, (0x67, 1, "7"), (0x68, 1, "8"), (0x69, 1, "9"));
        Key(0x6B, num + 3, 2, 1, "+", 2);
        Row(num, 3, (0x64, 1, "4"), (0x65, 1, "5"), (0x66, 1, "6"));
        Row(num, 4, (0x61, 1, "1"), (0x62, 1, "2"), (0x63, 1, "3"));
        Key(0x0D, num + 3, 4, 1, "Enter", 2);
        Row(num, 5, (0x60, 2, "0"), (0x6E, 1, "."));

        const double volume = 22;
        Key(0xAF, volume, 0, 1, "\uE995", 2);
        Key(0xAD, volume, 2, 1, "\uE74F", 2);
        Key(0xAE, volume, 4, 1, "\uE993", 2);

        canvas.Width = 23 * (Unit + Gap) - Gap + 2 * BlockGap;
        canvas.Height = Top(6) - Gap;
        Content = new Viewbox { Child = canvas, StretchDirection = StretchDirection.DownOnly };
    }

    /// <summary>Подсвечивает выбранную клавишу; 0 — ни одной.</summary>
    public void Mark(int key)
    {
        foreach (var (code, button) in buttons)
        {
            if (code == key) button.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
            else button.ClearValue(StyleProperty);
        }
    }

    private static IEnumerable<(int, double, string)> Letters(string letters) => letters.Select(c => ((int)c, 1.0, c.ToString()));

    private void Row(double column, int row, params (int Key, double Width, string Text)[] keys)
    {
        foreach (var (key, width, text) in keys)
        {
            Key(key, column, row, width, text);
            column += width;
        }
    }

    private void Key(int key, double column, int row, double width, string text, int rows = 1)
    {
        bool glyph = text[0] >= '\uE000';
        double block = column >= 18 ? 2 * BlockGap : column >= 15 ? BlockGap : 0;
        var button = new Button
        {
            Content = glyph ? new FontIcon { Glyph = text, FontSize = 14 } : new TextBlock { Text = text, FontSize = text.Length > 2 ? 11 : 13 },
            Width = width * (Unit + Gap) - Gap,
            Height = Top(row + rows) - Gap - Top(row),
            MinWidth = 0,
            Padding = new Thickness(0),
        };
        string name = Names.OfKey(key);
        AutomationProperties.SetName(button, name);
        if (glyph || text != name) ToolTipService.SetToolTip(button, name);
        button.Click += (_, _) => pick(key);
        Canvas.SetLeft(button, column * (Unit + Gap) + block);
        Canvas.SetTop(button, Top(row));
        canvas.Children.Add(button);
        buttons.Add((key, button));
    }

    private static double Top(int row) => row == 0 ? 0 : TopHeight + Gap + (row - 1) * (Unit + Gap);
}
