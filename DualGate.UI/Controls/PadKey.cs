using DS4Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;

namespace DualGate.Controls;

public enum PadSign { None, Cross, Circle, Square, Triangle }

/// <summary>Значок кнопки геймпада на кнопке программы, которая делает то же самое.</summary>
public sealed partial class PadKey : UserControl
{
    public static readonly DependencyProperty SignProperty = DependencyProperty.Register(
        nameof(Sign), typeof(PadSign), typeof(PadKey), new PropertyMetadata(PadSign.None, (d, _) => ((PadKey)d).Draw()));

    public PadSign Sign { get => (PadSign)GetValue(SignProperty); set => SetValue(SignProperty, value); }

    private PadModel model;

    /// <summary>Чья это кнопка: у PlayStation на ней фигура, у остальных — буква.</summary>
    public PadModel Model
    {
        get => model;
        set
        {
            if (model == value) return;
            model = value;
            Draw();
        }
    }

    public PadKey()
    {
        IsTabStop = false;
        VerticalAlignment = VerticalAlignment.Center;
        Margin = new Thickness(0, -2, 0, -2); // не растягивает кнопку
    }

    // Координаты заданы внутри круга 22×22. По центру фигуру не выравниваем: её размер считается вместе
    // с толщиной линии только справа и снизу, и она съезжала бы на полточки.
    private void Draw()
    {
        if (Sign != PadSign.None && !model.IsPlayStation())
        {
            string letter = model.NameOf(Sign switch
            {
                PadSign.Cross => DS4Controls.Cross,
                PadSign.Circle => DS4Controls.Circle,
                PadSign.Square => DS4Controls.Square,
                _ => DS4Controls.Triangle,
            });
            Content = Load($$"""<TextBlock Text="{{letter}}" FontSize="12" FontWeight="SemiBold" HorizontalAlignment="Center" VerticalAlignment="Center" />""");
            return;
        }
        string figure = Sign switch
        {
            PadSign.Cross => "M7,7 L15,15 M15,7 L7,15",
            PadSign.Circle => "M6,11 A5,5 0 1 1 16,11 A5,5 0 1 1 6,11 Z",
            PadSign.Square => "M7,7 H15 V15 H7 Z",
            PadSign.Triangle => "M11,5.5 L16,14 H6 Z",
            _ => "",
        };
        Content = Load($$"""<Path Data="{{figure}}" Stroke="{ThemeResource TextFillColorPrimaryBrush}" StrokeThickness="1.5" StrokeLineJoin="Round" />""");
    }

    private static UIElement Load(string mark) => (UIElement)XamlReader.Load($$"""
        <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" Width="22" Height="22">
            <Ellipse Fill="{ThemeResource ControlAltFillColorQuarternaryBrush}" />
            {{mark}}
        </Grid>
        """);
}
