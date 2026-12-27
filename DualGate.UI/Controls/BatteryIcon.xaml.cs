using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DualGate.Controls;

/// <summary>Заряд батареи: до 20% красный, до 40% жёлтый, дальше зелёный.</summary>
public sealed partial class BatteryIcon : UserControl
{
    private const double FullWidth = 22;

    public static readonly DependencyProperty LevelProperty = DependencyProperty.Register(
        nameof(Level), typeof(int), typeof(BatteryIcon), new PropertyMetadata(0, (d, _) => ((BatteryIcon)d).Show()));

    public int Level { get => (int)GetValue(LevelProperty); set => SetValue(LevelProperty, value); }

    public BatteryIcon()
    {
        InitializeComponent();
        Show();
    }

    private void Show()
    {
        int level = Math.Clamp(Level, 0, 100);
        var fill = level <= 20 ? Low : level <= 40 ? Middle : High;
        foreach (var part in new[] { Low, Middle, High })
            part.Visibility = part == fill && level > 0 ? Visibility.Visible : Visibility.Collapsed;
        fill.Width = Math.Max(3, FullWidth * level / 100);
    }
}
