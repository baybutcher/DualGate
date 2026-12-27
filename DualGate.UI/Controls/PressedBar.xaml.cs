using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DualGate.Controls;

/// <summary>Полоса над рисунком геймпада: что нажато и короткая вибрация.</summary>
public sealed partial class PressedBar : UserControl
{
    public PressedBar() => InitializeComponent();

    /// <summary>Нажата кнопка вибрации: сила сильного и слабого мотора (0–1), длительность в секундах.</summary>
    public event Action<double, double, double> Impulse;

    public string Text { set { if (Message.Text != value) Message.Text = value; } }

    private void OnLight(object sender, RoutedEventArgs e) => Impulse?.Invoke(0, 0.6, 0.3);
    private void OnMedium(object sender, RoutedEventArgs e) => Impulse?.Invoke(0.6, 0.6, 0.5);
    private void OnStrong(object sender, RoutedEventArgs e) => Impulse?.Invoke(1, 1, 0.8);
}
