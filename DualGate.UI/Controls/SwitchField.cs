using DualGate.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace DualGate.Controls;

/// <summary>Переключатель в виде поля, вровень со списками и числами таблицы: слева слово, справа сам переключатель. Нажимается всё поле.</summary>
public static class SwitchField
{
    public static ToggleButton Create()
    {
        var text = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        // Только рисует состояние: нажатия и клавиатуру берёт поле. Справа внутри него 12 пустых точек, их убирает отступ.
        var knob = new ToggleSwitch
        {
            Style = (Style)Application.Current.Resources["CardToggleStyle"],
            Margin = new Thickness(0, -6, -12, -6),
            HorizontalAlignment = HorizontalAlignment.Right,
            IsHitTestVisible = false,
            IsTabStop = false,
        };
        AutomationProperties.SetAccessibilityView(knob, AccessibilityView.Raw);
        var button = new ToggleButton
        {
            Height = 32,
            Padding = new Thickness(11, 0, 10, 0),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Center,
            Content = new Grid { Children = { text, knob } },
        };
        // Включённое поле не заливается цветом: цветной только сам переключатель.
        foreach (var (state, fill) in new[] { ("", "Default"), ("PointerOver", "Secondary"), ("Pressed", "Tertiary"), ("Disabled", "Disabled") })
        {
            button.Resources["ToggleButtonBackgroundChecked" + state] = Brush($"ControlFillColor{fill}Brush");
            button.Resources["ToggleButtonBorderBrushChecked" + state] = Brush("ControlStrokeColorDefaultBrush");
            button.Resources["ToggleButtonForegroundChecked" + state] = Brush(state == "Disabled" ? "TextFillColorDisabledBrush" : "TextFillColorPrimaryBrush");
        }
        button.Checked += (_, _) => Update();
        button.Unchecked += (_, _) => Update();
        Update();
        return button;

        void Update()
        {
            knob.IsOn = button.IsChecked == true;
            text.Text = Loc.Get(knob.IsOn ? "Ui.On" : "Ui.Off");
        }
    }

    private static Brush Brush(string key) => ThemeBrush.Get(key);
}
