using Microsoft.UI.Xaml.Controls;

namespace DualGate.Controls;

/// <summary>Числовое поле, в котором нельзя набрать букву. Минус — только если есть отрицательные значения, точка — только у дробных (запятая сама становится точкой).</summary>
public sealed partial class DigitsBox : NumberBox
{
    private TextBox input;

    public DigitsBox() => NumberFormatter = SliderField.Formatter(1);

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (input is not null)
        {
            input.BeforeTextChanging -= OnTyping;
            input.TextChanging -= OnTyped;
        }
        input = GetTemplateChild("InputBox") as TextBox;
        if (input is null) return;
        input.BeforeTextChanging += OnTyping;
        input.TextChanging += OnTyped;
    }

    private void OnTyping(TextBox sender, TextBoxBeforeTextChangingEventArgs e)
    {
        bool negative = Minimum < 0, fraction = Minimum % 1 != 0 || SmallChange % 1 != 0;
        e.Cancel = !e.NewText.All(c => char.IsDigit(c) || (c == '-' && negative) || (c is ',' or '.' && fraction));
    }

    // Разбор числа понимает только точку, а на русской цифровой клавиатуре — запятая.
    private static void OnTyped(TextBox sender, TextBoxTextChangingEventArgs e)
    {
        if (!sender.Text.Contains(',')) return;
        int caret = sender.SelectionStart;
        sender.Text = sender.Text.Replace(',', '.');
        sender.SelectionStart = caret;
    }
}
