using DS4Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Path = Microsoft.UI.Xaml.Shapes.Path;
using Windows.Foundation;

namespace DualGate.Controls;

/// <summary>Эффект курка: сила в каждой из десяти частей хода (дрожь — штрихами, рывок тетивы — рамкой), под ней теми же частями — насколько курок нажат.</summary>
public sealed partial class TriggerCurve : UserControl
{
    private const double FullHeight = 56, EmptyHeight = 3;
    private readonly Rectangle[] bars = new Rectangle[TriggerBlock.ZoneCount];
    private readonly Path[] stripes = new Path[TriggerBlock.ZoneCount];
    private readonly ScaleTransform[] pressed = new ScaleTransform[TriggerBlock.ZoneCount];
    private readonly Grid columns, travel;
    private double[] shown;
    private (int Zone, int Strength) snap;
    private readonly Rectangle recoil = new() { VerticalAlignment = VerticalAlignment.Bottom, RadiusX = 2, RadiusY = 2, StrokeThickness = 1.5, Stroke = Brush("AccentFillColorDefaultBrush") };
    private bool shakes;

    /// <param name="live">Показывать нажатие курка.</param>
    /// <param name="stretch">Занять всю высоту, которую дадут.</param>
    public TriggerCurve(bool live, bool stretch = false)
    {
        columns = new Grid { ColumnSpacing = 4, MinHeight = FullHeight };
        travel = new Grid { ColumnSpacing = 4, Margin = new Thickness(0, 8, 0, 0) };
        for (int i = 0; i < bars.Length; i++)
        {
            columns.ColumnDefinitions.Add(new ColumnDefinition());
            travel.ColumnDefinitions.Add(new ColumnDefinition());
            bars[i] = Bar(columns, i, EmptyHeight, "ControlStrongFillColorDisabledBrush");
            stripes[i] = new Path { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left, Fill = Brush("AccentFillColorDefaultBrush") };
            Grid.SetColumn(stripes[i], i);
            columns.Children.Add(stripes[i]);
            Bar(travel, i, 4, "ControlStrongFillColorDisabledBrush");
            Bar(travel, i, 4, "AccentFillColorDefaultBrush").RenderTransform = pressed[i] = new ScaleTransform { ScaleX = 0 };
        }
        columns.Children.Add(recoil);
        columns.SizeChanged += (_, _) => { if (shakes) Draw(); }; // число штрихов зависит от ширины
        FrameworkElement effect = columns;
        if (stretch)
        {
            // Canvas не просит места под столбцы: иначе, однажды выросшие, они не дали бы плитке уменьшиться
            effect = new Canvas { MinHeight = FullHeight, Children = { columns } };
            effect.SizeChanged += (_, e) =>
            {
                (columns.Width, columns.Height) = (e.NewSize.Width, e.NewSize.Height);
                Draw();
            };
        }
        var root = new Grid { Margin = new Thickness(0, 8, 0, 8), Children = { effect, travel } };
        root.RowDefinitions.Add(new RowDefinition { Height = stretch ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(travel, 1);
        Content = root;
        IsTabStop = false;
        IsLive = live;
        IsEnabledChanged += (_, _) => Opacity = IsEnabled ? 1 : 0.4;
        Show(null);
    }

    private static Rectangle Bar(Grid grid, int column, double height, string brush)
    {
        var bar = new Rectangle { Height = height, VerticalAlignment = VerticalAlignment.Bottom, RadiusX = 2, RadiusY = 2, Fill = Brush(brush) };
        Grid.SetColumn(bar, column);
        grid.Children.Add(bar);
        return bar;
    }

    private static Brush Brush(string key) => ThemeBrush.Get(key);

    /// <summary>Показывать ли нажатие курка.</summary>
    public bool IsLive { set => travel.Visibility = value ? Visibility.Visible : Visibility.Collapsed; }

    /// <summary>Насколько нажат курок, 0–1.</summary>
    public double Position
    {
        set
        {
            for (int i = 0; i < pressed.Length; i++) pressed[i].ScaleX = Math.Clamp(value * pressed.Length - i, 0, 1);
        }
    }

    public void Show(byte[] block)
    {
        double[] curve = TriggerBlock.Curve(block);
        var back = TriggerBlock.Snap(block);
        bool shaking = TriggerBlock.Shakes(block);
        if (shown is not null && shakes == shaking && snap == back && shown.SequenceEqual(curve)) return;
        (shown, shakes, snap) = (curve, shaking, back);
        Draw();
        AutomationProperties.SetName(this, string.Join(' ', curve.Select(value => Math.Round(value))));
    }

    private void Draw()
    {
        double full = double.IsNaN(columns.Height) ? FullHeight : columns.Height;
        double width = Math.Max(0, (columns.ActualWidth - columns.ColumnSpacing * (bars.Length - 1)) / bars.Length);
        recoil.Visibility = snap.Strength > 0 ? Visibility.Visible : Visibility.Collapsed;
        recoil.Height = full * snap.Strength / TriggerBlock.MaxStrength;
        Grid.SetColumn(recoil, snap.Zone);
        for (int i = 0; i < bars.Length; i++)
        {
            bool empty = shown[i] == 0;
            bars[i].Height = empty ? EmptyHeight : full * shown[i] / TriggerBlock.MaxStrength;
            bars[i].Fill = Brush(empty ? "ControlStrongFillColorDisabledBrush" : "AccentFillColorDefaultBrush");
            bool striped = shakes && !empty;
            bars[i].Visibility = striped || snap.Strength > 0 && i == snap.Zone ? Visibility.Collapsed : Visibility.Visible;
            stripes[i].Data = striped ? Lines(width, bars[i].Height) : null;
        }
    }

    // Повторяющийся градиент не годится: из-за него соседние части окна рисуются бледными.
    private static GeometryGroup Lines(double width, double height)
    {
        const double line = 2, step = 4;
        var group = new GeometryGroup();
        for (double x = 0; x + line <= width; x += step) group.Children.Add(new RectangleGeometry { Rect = new Rect(x, 0, line, height) });
        return group;
    }
}
