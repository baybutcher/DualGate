using DS4Windows;
using DualGate.Controls;
using DualGate.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace DualGate.Views;

/// <summary>Тест тачпада: пройденные клетки, след пальцев, нажатия.</summary>
public sealed partial class TouchTest : UserControl, ITestTab
{
    /// <summary>
    /// След пальца. Точки приходят ступеньками, поэтому линия идёт кривыми Безье через середины отрезков,
    /// а сами точки служат опорными. Берём их не чаще, чем через Step: из слишком частых снова выходят углы.
    /// Конец линии прямой: куда повернёт палец, ещё неизвестно.
    /// </summary>
    private sealed class Trail
    {
        private const double Step = 10;

        private readonly PathFigure figure = new();
        private readonly LineSegment tail = new();

        private Point anchor;

        public Path Shape { get; }
        public Point Last { get; private set; }
        public int Count { get; private set; }

        public Trail(Brush stroke) => Shape = new Path
        {
            Stroke = stroke,
            StrokeThickness = 4,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Opacity = 0.6,
            Data = new PathGeometry { Figures = { figure } },
        };

        /// <returns>false — точка близко к прежней, только сдвинулся конец линии.</returns>
        public bool Add(Point point)
        {
            tail.Point = Last = point;
            double x = point.X - anchor.X, y = point.Y - anchor.Y;
            if (Count > 0 && x * x + y * y < Step * Step) return false;
            if (Count++ == 0)
            {
                figure.StartPoint = point;
                figure.Segments.Add(tail);
            }
            else
            {
                var middle = new Point((anchor.X + point.X) / 2, (anchor.Y + point.Y) / 2);
                figure.Segments.Insert(figure.Segments.Count - 1, new QuadraticBezierSegment { Point1 = anchor, Point2 = middle });
            }
            anchor = point;
            return true;
        }

        public void RemoveFirst()
        {
            Count--;
            if (figure.Segments[0] is not QuadraticBezierSegment first) return;
            figure.StartPoint = first.Point2;
            figure.Segments.RemoveAt(0);
        }
    }

    private const double PadWidth = 640, Dot = 28, Gap = 12, MinWidthShown = 300, MaxWidthShown = 800;
    private const int MaxPoints = 3000, Columns = 12, Rows = 7;

    private readonly Canvas surface;
    private readonly Grid cells, lit, numbers, host;
    private readonly StackPanel page;
    private readonly Rectangle click;
    private readonly Ellipse[] fingers;
    private readonly TextBlock coverage, count, clicks;
    private readonly bool[] visited = new bool[Columns * Rows];
    private readonly Trail[] lines = new Trail[2];
    private readonly Queue<Trail> drawn = new();
    private int points, visitedCount, most, pressed;
    private bool? wasPressed;
    private bool wasCircle = true; // кружок могли зажать ещё до открытия

    public TouchTest()
    {
        const string ns = "xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'";
        string Cells(string name, string brush, string opacity) =>
            $"<Grid x:Name='{name}' RowSpacing='4' ColumnSpacing='4' RowDefinitions='{string.Join(',', Enumerable.Repeat('*', Rows))}' ColumnDefinitions='{string.Join(',', Enumerable.Repeat('*', Columns))}'>"
            + string.Concat(Enumerable.Range(0, Columns * Rows).Select(i =>
                $"<Rectangle Grid.Row='{i / Columns}' Grid.Column='{i % Columns}' RadiusX='4' RadiusY='4' Opacity='{opacity}' Fill='{{ThemeResource {brush}}}' />"))
            + "</Grid>";
        var pad = (Border)XamlReader.Load($$"""
            <Border {{ns}} CornerRadius="8" FlowDirection="LeftToRight">
                <Canvas x:Name="Surface">
                    {{Cells("Cells", "ControlAltFillColorQuarternaryBrush", "1")}}
                    {{Cells("Lit", "AccentFillColorDefaultBrush", "0")}}
                    <Rectangle x:Name="Click" RadiusX="8" RadiusY="8" Fill="{ThemeResource AccentFillColorDefaultBrush}" Opacity="0" />
                    <Ellipse x:Name="First" Canvas.ZIndex="1" Width="28" Height="28" Fill="{ThemeResource AccentFillColorDefaultBrush}" Visibility="Collapsed" />
                    <Ellipse x:Name="Second" Canvas.ZIndex="1" Width="28" Height="28" Fill="{ThemeResource AccentFillColorDefaultBrush}" Visibility="Collapsed" />
                </Canvas>
            </Border>
            """);
        surface = (Canvas)pad.FindName("Surface");
        (cells, lit) = ((Grid)pad.FindName("Cells"), (Grid)pad.FindName("Lit"));
        click = (Rectangle)pad.FindName("Click");
        fingers = [(Ellipse)pad.FindName("First"), (Ellipse)pad.FindName("Second")];
        surface.Width = cells.Width = lit.Width = click.Width = PadWidth;

        string Number(string name, string key) => $$"""
            <StackPanel>
                <TextBlock x:Name="{{name}}" Style="{StaticResource SubtitleTextBlockStyle}" HorizontalAlignment="Center" />
                <TextBlock Text="{{Loc.Get(key)}}" Style="{StaticResource SecondaryTextStyle}" HorizontalAlignment="Center" />
            </StackPanel>
            """;
        numbers = (Grid)XamlReader.Load($$"""
            <Grid {{ns}} ColumnDefinitions="*,Auto">
                <StackPanel Orientation="Horizontal" Spacing="32">
                    {{Number("Coverage", "Ui.TouchCoverage")}}
                    {{Number("Count", "Ui.TouchFingers")}}
                    {{Number("Clicks", "Ui.TouchClicks")}}
                </StackPanel>
                <Button x:Name="Clear" Grid.Column="1" VerticalAlignment="Center" AutomationProperties.Name="{{Loc.Get("Clear")}}" />
            </Grid>
            """);
        TextBlock Find(string name) => (TextBlock)numbers.FindName(name);
        (coverage, count, clicks) = (Find("Coverage"), Find("Count"), Find("Clicks"));
        var clear = (Button)numbers.FindName("Clear");
        clear.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { new TextBlock { Text = Loc.Get("Clear"), VerticalAlignment = VerticalAlignment.Center }, new PadKey { Sign = PadSign.Circle } },
        };
        clear.Click += (_, _) => Stop();

        page = new StackPanel { Spacing = Gap, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Children = { new Viewbox { Child = pad }, numbers } };
        host = new Grid { Margin = new Thickness(20, 0, 20, 20), Children = { page } };
        host.SizeChanged += (_, _) => Fit();
        numbers.SizeChanged += (_, _) => Fit();
        Content = host;
    }

    /// <summary>Тачпад растёт вместе с окном, но так, чтобы всё помещалось без прокрутки.</summary>
    private void Fit()
    {
        if (!(surface.Height > 0)) return;
        double byHeight = (host.ActualHeight - numbers.ActualHeight - Gap) * PadWidth / surface.Height;
        page.Width = Math.Max(MinWidthShown, Math.Min(Math.Min(host.ActualWidth, byHeight), MaxWidthShown));
    }

    public void Show(TestFrame frame)
    {
        double scale = PadWidth / frame.PadWidth;
        double height = frame.PadHeight * scale;
        if (surface.Height != height)
        {
            surface.Height = cells.Height = lit.Height = click.Height = height;
            Fit();
        }

        var state = frame.Raw;
        if (state.Circle && !wasCircle) Stop();
        wasCircle = state.Circle;
        Finger(0, state.TrackPadTouch0, scale);
        Finger(1, state.TrackPadTouch1, scale);
        int now = (state.TrackPadTouch0.IsActive ? 1 : 0) + (state.TrackPadTouch1.IsActive ? 1 : 0);
        most = Math.Max(most, now);
        if (state.TouchButton && wasPressed == false) pressed++;
        wasPressed = state.TouchButton;
        double opacity = state.TouchButton ? 0.3 : 0;
        if (click.Opacity != opacity) click.Opacity = opacity;

        Set(coverage, $"{visitedCount * 100 / visited.Length}%");
        Set(count, $"{now} / {most}");
        Set(clicks, $"{pressed}");
    }

    public void Stop()
    {
        foreach (var line in drawn) surface.Children.Remove(line.Shape);
        drawn.Clear();
        lines[0] = lines[1] = null;
        foreach (var cell in lit.Children) cell.Opacity = 0;
        Array.Clear(visited);
        points = visitedCount = most = pressed = 0;
        wasPressed = null;
    }

    private void Finger(int index, DS4State.TrackPadTouch touch, double scale)
    {
        var dot = fingers[index];
        dot.Visibility = touch.IsActive ? Visibility.Visible : Visibility.Collapsed;
        if (!touch.IsActive)
        {
            lines[index] = null; // следующее касание — новая линия
            return;
        }

        var point = new Point(Math.Clamp(touch.X * scale, 0, PadWidth), Math.Clamp(touch.Y * scale, 0, surface.Height));
        Canvas.SetLeft(dot, point.X - Dot / 2);
        Canvas.SetTop(dot, point.Y - Dot / 2);
        if (lines[index] is not { } line)
        {
            lines[index] = line = new Trail(dot.Fill);
            surface.Children.Add(line.Shape);
            drawn.Enqueue(line);
        }
        if (line.Count > 0 && line.Last == point) return;
        Visit(line.Count > 0 ? line.Last : point, point);
        if (!line.Add(point)) return;
        points++;
        while (points > MaxPoints && drawn.Count > 0)
        {
            var oldest = drawn.Peek();
            points--;
            oldest.RemoveFirst();
            if (oldest.Count > 0 || Array.IndexOf(lines, oldest) >= 0) break;
            surface.Children.Remove(drawn.Dequeue().Shape);
        }
    }

    /// <summary>Отмечает клетки на пути пальца: за кадр он может пройти несколько.</summary>
    private void Visit(Point from, Point to)
    {
        double x = to.X - from.X, y = to.Y - from.Y;
        int steps = 1 + (int)(Math.Sqrt(x * x + y * y) / 10);
        for (int i = 0; i <= steps; i++)
        {
            int column = Math.Min(Columns - 1, (int)((from.X + x * i / steps) / PadWidth * Columns));
            int row = Math.Min(Rows - 1, (int)((from.Y + y * i / steps) / surface.Height * Rows));
            int cell = row * Columns + column;
            if (visited[cell]) continue;
            visited[cell] = true;
            visitedCount++;
            lit.Children[cell].Opacity = 0.35;
        }
    }

    private static void Set(TextBlock block, string value)
    {
        if (block.Text != value) block.Text = value;
    }
}
