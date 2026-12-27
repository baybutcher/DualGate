using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace DualGate.Controls;

/// <summary>Рисунок контроллера с невидимыми кнопками поверх. Масштабируется целиком.</summary>
public sealed partial class HotspotImage : UserControl
{
    private readonly Canvas canvas;

    /// <param name="picture">Рисунок в тех же единицах, что и области.</param>
    public HotspotImage(double width, double height, FrameworkElement picture)
    {
        (picture.Width, picture.Height) = (width, height);
        canvas = new Canvas { Width = width, Height = height, Children = { picture } };
        Content = new Viewbox { Child = canvas, Stretch = Stretch.Uniform };
    }

    public Button Add(double left, double top, double width, double height, string name, Action click)
    {
        var button = new Button
        {
            Width = width,
            Height = height,
            MinWidth = 0,
            MinHeight = 0,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(0),
            Background = new SolidColorBrush(Colors.Transparent),
        };
        // Выбранное показывает сам рисунок: области остаются невидимыми и под курсором.
        button.Resources["ButtonBackgroundPointerOver"] = button.Resources["ButtonBackgroundPressed"] = button.Background;
        button.Click += (_, _) => click();
        Canvas.SetLeft(button, left);
        Canvas.SetTop(button, top);
        SetName(button, name);
        canvas.Children.Add(button);
        return button;
    }

    public static void SetName(Control control, string name, string tip = null)
    {
        AutomationProperties.SetName(control, name);
        ToolTipService.SetToolTip(control, tip ?? name);
    }

}
