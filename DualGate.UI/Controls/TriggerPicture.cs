using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace DualGate.Controls;

/// <summary>Курок на рисунке геймпада: по мере нажатия темнеет и наклоняется от смотрящего, рядом шкала хода (только у нажатого).</summary>
internal sealed class TriggerPicture
{
    private const double ScaleTop = 36, ScaleStep = 4;
    private const int Ticks = 11;

    private readonly Path shape, dark, edge, scale;
    private readonly GeometryGroup lit = new();
    private readonly TextBlock percent;
    private readonly bool right;
    private TriggerShape outline = TriggerShape.Xbox;
    private int shown = -1;
    private bool held;

    public TriggerPicture(Path shape, Path dark, Path edge, Path scale, Path scaleLit, TextBlock percent, bool right)
    {
        (this.shape, this.dark, this.edge, this.scale, this.percent, this.right) = (shape, dark, edge, scale, percent, right);
        var all = new GeometryGroup();
        for (int i = 0; i < Ticks; i++) all.Children.Add(Tick(i));
        scale.Data = all;
        scaleLit.Data = lit;
        Show(0);
    }

    /// <summary>Контур курка: у каждого геймпада свой.</summary>
    public TriggerShape Outline
    {
        set
        {
            outline = value;
            byte last = (byte)Math.Max(0, shown);
            shown = -1;
            Show(last);
        }
    }

    /// <summary>Цвета курка; без заливки и линии — цвета темы из разметки.</summary>
    public void Paint(Brush fill, Brush line, Brush pressed)
    {
        dark.Fill = pressed;
        if (fill is null)
        {
            shape.ClearValue(Microsoft.UI.Xaml.Shapes.Shape.FillProperty);
            shape.ClearValue(Microsoft.UI.Xaml.Shapes.Shape.StrokeProperty);
            return;
        }
        (shape.Fill, shape.Stroke) = (fill, line);
    }

    /// <summary>Курок всегда в зажатом виде и без шкалы: для неподвижного рисунка.</summary>
    public void Hold()
    {
        held = true;
        scale.Visibility = Visibility.Collapsed;
        percent.Text = "";
        shown = -1;
        Show(0);
    }

    public void Show(byte value)
    {
        if (value == shown) return;
        shown = value;
        double part = value / 255.0;
        double tilt = held ? 1 : part;
        shape.Data = outline.At(tilt, right);
        dark.Data = outline.At(tilt, right);
        edge.Data = outline.At(tilt, right);
        dark.Opacity = part * 0.75;
        // У самого конца хода контур гаснет плавно: иначе он горит, пока пружина не дожмёт курок до нуля.
        edge.Opacity = Math.Min(1, part * 5);

        if (held) return;

        int count = value == 0 ? 0 : Math.Max(1, (int)Math.Round(part * Ticks));
        while (lit.Children.Count > count) lit.Children.RemoveAt(lit.Children.Count - 1);
        while (lit.Children.Count < count) lit.Children.Add(Tick(lit.Children.Count));
        scale.Visibility = value == 0 ? Visibility.Collapsed : Visibility.Visible;
        percent.Text = value == 0 ? "" : $"{value * 100 / 255}%";
        Canvas.SetTop(percent, ScaleTop + (1 - part) * (Ticks - 1) * ScaleStep - 7);
    }

    private double Side(double x) => right ? 2 * PadLayout.Center - x : x;

    /// <summary>Деление шкалы, снизу вверх.</summary>
    private LineGeometry Tick(int i)
    {
        double y = ScaleTop + (Ticks - 1 - i) * ScaleStep;
        return new LineGeometry { StartPoint = new Point(Side(i % 5 == 0 ? 95 : 98), y), EndPoint = new Point(Side(105), y) };
    }
}
