using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace DualGate.Controls;

/// <summary>Переключатель связки двух столбцов: включён — цветная цепочка, выключен — серая перечёркнутая.</summary>
public sealed class LinkToggle : UserControl
{
    private readonly ToggleButton button;

    public bool? IsChecked { get => button.IsChecked; set => button.IsChecked = value; }

    public event RoutedEventHandler Click { add => button.Click += value; remove => button.Click -= value; }

    public LinkToggle(string text)
    {
        var icon = new FontIcon { Glyph = "\uE71B", FontSize = 16 };
        var slash = new Line { X1 = 2, Y1 = 2, X2 = 14, Y2 = 14, StrokeThickness = 1.5, Stroke = Brush("TextFillColorSecondaryBrush") };
        button = new ToggleButton
        {
            Margin = new Thickness(-8, 0, 0, 0), // значок вровень с подписями под ним
            Padding = new Thickness(8, 5, 8, 6),
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Children = { new Grid { Width = 16, Height = 16, Children = { icon, slash } }, new TextBlock { Text = text } },
            },
        };
        AutomationProperties.SetName(button, text);
        foreach (string state in new[] { "", "Checked" })
        {
            Set("Background" + state, "SubtleFillColorTransparentBrush");
            Set("Background" + state + "PointerOver", "SubtleFillColorSecondaryBrush");
            Set("Background" + state + "Pressed", "SubtleFillColorTertiaryBrush");
            foreach (string part in new[] { "", "PointerOver", "Pressed" })
            {
                Set("BorderBrush" + state + part, "SubtleFillColorTransparentBrush");
                Set("Foreground" + state + part, "TextFillColorPrimaryBrush");
            }
        }
        button.Checked += (_, _) => Update();
        button.Unchecked += (_, _) => Update();
        Update();

        IsTabStop = false;
        VerticalAlignment = VerticalAlignment.Center;
        Content = button;

        void Set(string part, string brush) => button.Resources["ToggleButton" + part] = Brush(brush);
        void Update()
        {
            bool on = button.IsChecked == true;
            icon.Foreground = Brush(on ? "AccentTextFillColorPrimaryBrush" : "TextFillColorSecondaryBrush");
            slash.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    private static Brush Brush(string key) => ThemeBrush.Get(key);
}
