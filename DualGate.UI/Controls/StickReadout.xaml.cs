using DualGate.Services;
using DualGate.Views;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace DualGate.Controls;

/// <summary>Показания вокруг стика: оси, отклонение и угол. Видны, только пока стик отклонён.</summary>
public sealed partial class StickReadout : UserControl
{
    private const double Radius = 62, Active = 0.08, BoxWidth = 34, BoxHeight = 14;

    private readonly List<(double At, TextBlock Text)> xNumbers = [], yNumbers = [];

    public StickReadout()
    {
        InitializeComponent();
        var ticks = new GeometryGroup();
        for (int angle = 0; angle < 360; angle += 10)
        {
            double x = Math.Cos(angle * Math.PI / 180), y = Math.Sin(angle * Math.PI / 180), inner = Radius - (angle % 30 == 0 ? 6 : 3);
            ticks.Children.Add(new LineGeometry { StartPoint = new Point(x * inner, y * inner), EndPoint = new Point(x * Radius, y * Radius) });
        }
        Marks.Data = ticks;
        Mirrored = false;
    }

    /// <summary>Тёмная подложка под показаниями.</summary>
    public bool Plate { set => Plates.Visibility = value ? Visibility.Visible : Visibility.Collapsed; }

    /// <summary>Подпись оси Y справа, а не слева: у правого стика, чтобы не задевать левый.</summary>
    public bool Mirrored
    {
        set
        {
            Canvas.SetLeft(YBox, value ? Radius + 10 : -Radius - 10 - BoxWidth);
            Canvas.SetLeft(YPlate, value ? Radius + 3 : -Radius - 3 - YPlate.Width);
            foreach (var plate in new[] { DistancePlate, AnglePlate }) Canvas.SetLeft(plate, value ? -46 - plate.Width : 46);
            BuildRulers(value ? 1 : -1);
            foreach (var text in new[] { Distance, Angle })
            {
                Canvas.SetLeft(text, value ? -48 - text.Width : 48);
                text.TextAlignment = value ? TextAlignment.Right : TextAlignment.Left;
            }
        }
    }

    /// <summary>Шкала X под кругом и Y сбоку: деления через 0.1, числа через 0.5.</summary>
    private void BuildRulers(int side)
    {
        var ticks = new GeometryGroup();
        Numbers.Children.Clear();
        xNumbers.Clear();
        yNumbers.Clear();
        for (int i = -10; i <= 10; i++)
        {
            double at = i * Radius / 10, near = Radius + 4, far = near + (i % 5 == 0 ? 6 : 3);
            ticks.Children.Add(new LineGeometry { StartPoint = new Point(at, near), EndPoint = new Point(at, far) });
            ticks.Children.Add(new LineGeometry { StartPoint = new Point(side * near, at), EndPoint = new Point(side * far, at) });
            if (i % 5 != 0) continue;
            string text = string.Create(Loc.Numbers, $"{i / 10.0:0.0}");
            xNumbers.Add((i / 10.0, Number(text, at - BoxWidth / 2, 74, TextAlignment.Center)));
            // Выше центра числа легли бы на D-pad и крестик: там только деления.
            if (i >= 0) yNumbers.Add((i / 10.0, Number(text, side < 0 ? -Radius - 12 - BoxWidth : Radius + 12, at - 6, side < 0 ? TextAlignment.Right : TextAlignment.Left)));
        }
        Rulers.Data = ticks;
    }

    private TextBlock Number(string text, double left, double top, TextAlignment align)
    {
        var block = new TextBlock { Text = text, Width = BoxWidth, TextAlignment = align, FontSize = 8.5, FontFamily = new FontFamily("Consolas"), Opacity = 0.8 };
        Canvas.SetLeft(block, left);
        Canvas.SetTop(block, top);
        Numbers.Children.Add(block);
        return block;
    }

    public void Show(byte rawX, byte rawY)
    {
        double x = TestFrame.Axis(rawX), y = TestFrame.Axis(rawY), distance = Math.Sqrt(x * x + y * y);
        double opacity = distance >= Active ? 1 : 0;
        if (Opacity != opacity) Opacity = opacity;
        if (opacity == 0) return;

        double onCircle = Radius / Math.Max(distance, 1);
        Canvas.SetLeft(Dot, x * onCircle - Dot.Width / 2);
        Canvas.SetTop(Dot, y * onCircle - Dot.Height / 2);
        (Ray.X2, Ray.Y2) = (x * onCircle, y * onCircle);
        Canvas.SetLeft(XBox, x * Radius - BoxWidth / 2);
        Canvas.SetTop(YBox, y * Radius - BoxHeight / 2);
        // Числа под рамкой со значением прячем: иначе они торчат из-под неё.
        foreach (var (at, text) in xNumbers) text.Opacity = Math.Abs(at - x) < 0.45 ? 0 : 0.8;
        foreach (var (at, text) in yNumbers) text.Opacity = Math.Abs(at - y) < 0.2 ? 0 : 0.8;
        Set(XText, string.Create(Loc.Numbers, $"{x:+0.00;-0.00;0.00}"));
        Set(YText, string.Create(Loc.Numbers, $"{y:+0.00;-0.00;0.00}"));
        Set(Distance, $"{Math.Min(distance, 1) * 100:0}%");
        Set(Angle, $"{(distance == 0 ? 0 : (Math.Atan2(-y, x) * 180 / Math.PI + 360) % 360):0}°");
    }

    private static void Set(TextBlock block, string text)
    {
        if (block.Text != text) block.Text = text;
    }
}
