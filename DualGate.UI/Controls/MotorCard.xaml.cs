using DualGate.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace DualGate.Controls;

/// <summary>Что человек почувствовал при проверке мотора.</summary>
public enum MotorResult { None, Clear, Weak, Rattle, Nothing }

/// <summary>Карточка мотора: что он получает сейчас и чем закончилась проверка. Нажатие — почувствовать его отдельно.</summary>
public sealed partial class MotorCard : UserControl
{
    private int power;

    public event Action Click;

    public MotorCard() => InitializeComponent();

    public string Title
    {
        get => TitleText.Text;
        set
        {
            TitleText.Text = value;
            AutomationProperties.SetName(Card, value);
        }
    }

    public string Hint { get => HintText.Text; set => HintText.Text = value; }
    public string Key { get => KeyText.Text; set => KeyText.Text = value; }

    public bool IsChosen { set => Card.Style = (Style)Resources[value ? "Chosen" : "Usual"]; }

    public MotorResult Result
    {
        set
        {
            ResultText.Text = value == MotorResult.None ? "" : Loc.Get("Ui.Motor" + value);
            ResultText.Style = (Style)Resources[value switch { MotorResult.Clear => "Good", MotorResult.Nothing => "Bad", _ => "Poor" }];
        }
    }

    public void Show(byte value)
    {
        if (value == power) return;
        power = value;
        PowerBar.Value = value;
        PowerText.Text = $"{Math.Round(value / 2.55)}%";
    }

    private void OnClick(object sender, RoutedEventArgs e) => Click?.Invoke();
}
