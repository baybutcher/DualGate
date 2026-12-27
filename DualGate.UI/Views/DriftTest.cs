using System.Diagnostics;
using System.Globalization;
using DualGate.Controls;
using DualGate.Services;
using DS4Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Shapes;
using Windows.System;

namespace DualGate.Views;

/// <summary>Дрифт: куда смотрят отпущенные стики. Их положение записывается 10 секунд.
/// Крестик начинает измерение, кружок отменяет.</summary>
public sealed partial class DriftTest : UserControl, ITestTab
{
    private const string Ns = "xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'";
    private const int Seconds = 10;

    private sealed class Stick
    {
        private const double Radius = 110, CenterX = 130, CenterY = 126;
        /// <summary>Сколько процентов хода помещается в круг и на сколько частей он поделён.</summary>
        private static readonly (double Percent, int Rings)[] scales = [(5, 5), (10, 5), (25, 5), (50, 5), (100, 4)];
        /// <summary>Больше такого размаха сам стик не даёт: его задели.</summary>
        private const double Touched = 0.15;

        private readonly List<(double X, double Y)> samples = [];
        private readonly Ellipse dot, mark;
        private readonly Ellipse[] rings;
        private readonly TextBlock[] labels;
        private int scale;
        /// <summary>Масштаб на экране: плавно догоняет выбранный.</summary>
        private double shown = scales[0].Percent;
        private readonly TextBlock now, average, peak, jitter, place, hint;
        private readonly TextBlock[] verdicts;

        public StackPanel Plot { get; }
        public Border Result { get; }

        public Stick(string title)
        {
            string marks = string.Concat(Enumerable.Range(1, 5).Select(i => $$"""
                <Ellipse x:Name="Ring{{i}}" StrokeThickness="1" StrokeDashArray="4,3" Stroke="{ThemeResource ControlStrongStrokeColorDefaultBrush}" />
                <TextBlock x:Name="Label{{i}}" Canvas.Left="134" FontSize="11" Foreground="{ThemeResource TextFillColorSecondaryBrush}" />
                """));
            Plot = (StackPanel)XamlReader.Load($$"""
                <StackPanel {{Ns}} Spacing="8">
                    <Canvas Width="260" Height="240" FlowDirection="LeftToRight">
                        <Line X1="20" Y1="126" X2="240" Y2="126" StrokeDashArray="4,3" Stroke="{ThemeResource ControlStrongStrokeColorDefaultBrush}" />
                        <Line X1="130" Y1="16" X2="130" Y2="236" StrokeDashArray="4,3" Stroke="{ThemeResource ControlStrongStrokeColorDefaultBrush}" />
                        <Ellipse Canvas.Left="20" Canvas.Top="16" Width="220" Height="220" StrokeThickness="1.5" Stroke="{ThemeResource ControlStrongStrokeColorDefaultBrush}" />
                        {{marks}}
                        <TextBlock x:Name="Now" Canvas.Left="200" Width="60" TextAlignment="Right" FontFamily="Consolas" Foreground="{ThemeResource TextFillColorSecondaryBrush}" />
                        <Ellipse x:Name="Mark" Width="16" Height="16" StrokeThickness="2" Stroke="{ThemeResource SystemFillColorSuccessBrush}" Visibility="Collapsed" />
                        <Ellipse x:Name="Dot" Width="8" Height="8" Fill="{ThemeResource TextFillColorPrimaryBrush}" />
                    </Canvas>
                    <TextBlock Text="{{title}}" HorizontalAlignment="Center" Foreground="{ThemeResource TextFillColorSecondaryBrush}" />
                </StackPanel>
                """);
            rings = [.. Enumerable.Range(1, 5).Select(i => (Ellipse)Plot.FindName("Ring" + i))];
            labels = [.. Enumerable.Range(1, 5).Select(i => (TextBlock)Plot.FindName("Label" + i))];
            Rings();
            now = (TextBlock)Plot.FindName("Now");
            dot = (Ellipse)Plot.FindName("Dot");
            mark = (Ellipse)Plot.FindName("Mark");

            string Verdict(string name, string color) =>
                $$"""<TextBlock x:Name="{{name}}" Text="{{Loc.Get("Ui." + name)}}" Style="{StaticResource BodyStrongTextBlockStyle}" Foreground="{ThemeResource SystemFillColor{{color}}Brush}" Visibility="Collapsed" />""";
            string Row(int row, string key, string name) => $$"""
                <TextBlock Grid.Row="{{row}}" Text="{{Loc.Get(key)}}" Foreground="{ThemeResource TextFillColorSecondaryBrush}" />
                <TextBlock x:Name="{{name}}" Grid.Row="{{row}}" Grid.Column="1" Style="{StaticResource BodyStrongTextBlockStyle}" />
                """;
            Result = (Border)XamlReader.Load($$"""
                <Border {{Ns}} Style="{StaticResource CardStyle}">
                    <Grid RowDefinitions="*,Auto,Auto">
                        <StackPanel Spacing="4">
                        <TextBlock Text="{{title}}" Foreground="{ThemeResource TextFillColorSecondaryBrush}" />
                        <TextBlock x:Name="Average" Style="{StaticResource TitleLargeTextBlockStyle}" />
                        <TextBlock Text="{{Loc.Get("Ui.DriftAverage")}}" Foreground="{ThemeResource TextFillColorSecondaryBrush}" Margin="0,0,0,8" />
                        {{Verdict("DriftNone", "Success")}}
                        {{Verdict("DriftSmall", "Success")}}
                        {{Verdict("DriftVisible", "Caution")}}
                        {{Verdict("DriftStrong", "Critical")}}
                        {{Verdict("DriftMoved", "Caution")}}
                        <TextBlock x:Name="Hint" TextWrapping="Wrap" MinHeight="40" Foreground="{ThemeResource TextFillColorSecondaryBrush}" />
                        </StackPanel>
                        <Border Grid.Row="1" Height="1" Margin="0,12" Background="{ThemeResource DividerStrokeColorDefaultBrush}" />
                        <Grid Grid.Row="2" RowSpacing="6">
                            <Grid.ColumnDefinitions><ColumnDefinition /><ColumnDefinition Width="Auto" /></Grid.ColumnDefinitions>
                            <Grid.RowDefinitions><RowDefinition /><RowDefinition /><RowDefinition /></Grid.RowDefinitions>
                            {{Row(0, "Ui.DriftPeak", "Peak")}}
                            {{Row(1, "Ui.DriftJitter", "Jitter")}}
                            {{Row(2, "Ui.DriftPlace", "Place")}}
                        </Grid>
                    </Grid>
                </Border>
                """);
            TextBlock Find(string name) => (TextBlock)Result.FindName(name);
            (average, peak, jitter, place, hint) = (Find("Average"), Find("Peak"), Find("Jitter"), Find("Place"), Find("Hint"));
            verdicts = [Find("DriftNone"), Find("DriftSmall"), Find("DriftVisible"), Find("DriftStrong"), Find("DriftMoved")];
        }

        public void Begin()
        {
            samples.Clear();
            mark.Visibility = Visibility.Visible;
        }

        public void End() => mark.Visibility = Visibility.Collapsed;

        public void Show(byte rawX, byte rawY, bool measuring)
        {
            double x = TestFrame.Axis(rawX), y = TestFrame.Axis(rawY), distance = Math.Sqrt(x * x + y * y);
            Zoom(distance * 100);
            // За край точка не уходит, но направление остаётся верным.
            double zoom = Radius / Math.Max(shown / 100, distance);
            foreach (var part in new[] { dot, mark })
            {
                Canvas.SetLeft(part, CenterX + x * zoom - part.Width / 2);
                Canvas.SetTop(part, CenterY + y * zoom - part.Height / 2);
            }
            string text = string.Create(Loc.Numbers, $"{distance * 100:0.0}%");
            if (now.Text != text) now.Text = text;
            if (!measuring) return;
            samples.Add((x, y));
        }

        /// <summary>Подбирает масштаб под отклонение и плавно к нему переходит.</summary>
        private void Zoom(double percent)
        {
            while (scale < scales.Length - 1 && percent > scales[scale].Percent) scale++;
            // Обратно — чуть раньше границы, иначе на ней масштаб мигает.
            while (scale > 0 && percent < scales[scale - 1].Percent * 0.9) scale--;
            double target = scales[scale].Percent;
            if (shown == target) return;
            shown *= Math.Pow(target / shown, 0.18);
            if (Math.Abs(shown / target - 1) < 0.005) shown = target;
            Rings();
        }

        private void Rings()
        {
            var (percent, count) = scales[scale];
            for (int i = 0; i < rings.Length; i++)
            {
                double value = percent * (i + 1) / count, radius = Radius * value / shown;
                bool visible = i < count && radius <= Radius + 0.5;
                // Последнее кольцо совпадает с краем круга: у него нужна только подпись.
                rings[i].Visibility = visible && radius < Radius - 0.5 ? Visibility.Visible : Visibility.Collapsed;
                labels[i].Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                if (!visible) continue;
                rings[i].Width = rings[i].Height = radius * 2;
                Canvas.SetLeft(rings[i], CenterX - radius);
                Canvas.SetTop(rings[i], CenterY - radius);
                Canvas.SetTop(labels[i], CenterY - radius - 15);
                string text = string.Create(Loc.Numbers, $"{value:0.#}%");
                if (labels[i].Text != text) labels[i].Text = text;
            }
        }

        /// <summary>Считает итог по всей записи.</summary>
        public void Summary()
        {
            if (samples.Count == 0) return;
            double middleX = samples.Average(s => s.X), middleY = samples.Average(s => s.Y);
            double mean = samples.Average(Distance);
            var farthest = samples.MaxBy(Distance);
            average.Text = string.Create(Loc.Numbers, $"{mean * 100:0.0} %");
            peak.Text = string.Create(Loc.Numbers, $"{Distance(farthest) * 100:0.0}%");
            jitter.Text = string.Create(Loc.Numbers, $"{Math.Sqrt(samples.Average(s => Math.Pow(s.X - middleX, 2) + Math.Pow(s.Y - middleY, 2))) * 100:0.0}%");
            place.Text = string.Create(Loc.Numbers, $"X {farthest.X:+0.000;-0.000;0.000}, Y {farthest.Y:+0.000;-0.000;0.000}");

            bool moved = samples.Max(s => s.X) - samples.Min(s => s.X) > Touched || samples.Max(s => s.Y) - samples.Min(s => s.Y) > Touched;
            int verdict = moved ? 4 : mean switch { < 0.02 => 0, < 0.05 => 1, < 0.12 => 2, _ => 3 };
            for (int i = 0; i < verdicts.Length; i++) verdicts[i].Visibility = i == verdict ? Visibility.Visible : Visibility.Collapsed;
            hint.Text = Loc.Get("Ui." + verdicts[verdict].Name + "Hint");
        }

        private static double Distance((double X, double Y) s) => Math.Sqrt(s.X * s.X + s.Y * s.Y);
    }

    private readonly Stick left = new(Loc.Get("Ui.LeftStick")), right = new(Loc.Get("Ui.RightStick"));
    private readonly Stopwatch time = new();
    private readonly InfoBar info = new() { IsOpen = true, IsClosable = false, Message = Loc.Get("Ui.DriftHint") };
    private readonly Button start;
    private readonly TextBlock command = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly PadKey sign = new();
    private (bool Cross, bool Circle)? before; // null — первый кадр: кнопку могли нажать ещё до открытия вкладки
    private readonly ProgressBar bar = new() { Maximum = Seconds };
    private readonly TextBlock remaining = new() { HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly Viewbox plots;
    private readonly StackPanel progress;
    private readonly Grid results;

    public FrameworkElement Action => start;

    public DriftTest()
    {
        // Круги растут вместе с окном, но не больше чем в полтора раза.
        plots = new Viewbox { MaxHeight = 400, Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 40, HorizontalAlignment = HorizontalAlignment.Center, Children = { left.Plot, right.Plot } } };
        progress = new StackPanel { Spacing = 12, VerticalAlignment = VerticalAlignment.Bottom, Children = { bar, remaining } };
        results = new Grid { MaxWidth = 882, MaxHeight = 465, ColumnSpacing = 12, ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition() }, Children = { left.Result, right.Result } };
        Grid.SetColumn(right.Result, 1);
        start = new Button { Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { command, sign } } };
        // Те же кнопки Windows может прислать как нажатие на то, что сейчас в фокусе.
        PreviewKeyDown += SkipGamepad;
        start.PreviewKeyDown += SkipGamepad;
        start.Click += (_, _) =>
        {
            if (time.IsRunning) Stop();
            else Begin();
        };
        Grid.SetRow(info, 1);
        Grid.SetRow(progress, 1);
        Grid.SetRowSpan(results, 2);
        Content = new Grid
        {
            RowSpacing = 16,
            Margin = new Thickness(20, 0, 20, 20),
            RowDefinitions = { new RowDefinition(), new RowDefinition { Height = GridLength.Auto } },
            Children = { plots, info, progress, results },
        };
        Stop();
    }

    public void Show(TestFrame frame)
    {
        sign.Model = PadModels.For(frame.Device);
        Keys(frame.Raw);
        bool measuring = time.IsRunning;
        left.Show(frame.Raw.LX, frame.Raw.LY, measuring);
        right.Show(frame.Raw.RX, frame.Raw.RY, measuring);
        if (!measuring) return;

        double passed = time.Elapsed.TotalSeconds;
        bar.Value = passed;
        string text = Loc.Format("Ui.DriftRunning", Math.Max(1, (int)Math.Ceiling(Seconds - passed)));
        if (remaining.Text != text) remaining.Text = text;
        if (passed < Seconds) return;
        left.Summary();
        right.Summary();
        End("Ui.DriftAgain", results);
    }

    public void Stop()
    {
        before = null;
        End("Ui.DriftStart", info);
    }

    private void Keys(DS4State state)
    {
        var now = (state.Cross, state.Circle);
        if (before is { } was)
        {
            if (!time.IsRunning && now.Cross && !was.Cross) Begin();
            else if (time.IsRunning && now.Circle && !was.Circle) Stop();
        }
        before = now;
    }

    private static void SkipGamepad(object sender, KeyRoutedEventArgs e) =>
        e.Handled |= e.Key is >= VirtualKey.GamepadA and <= VirtualKey.GamepadRightThumbstickLeft;

    private void Command(string key, PadSign button)
    {
        command.Text = Loc.Get(key);
        AutomationProperties.SetName(start, command.Text);
        sign.Sign = button;
    }

    private void Begin()
    {
        left.Begin();
        right.Begin();
        bar.Value = 0;
        time.Restart();
        Only(progress);
        Command("Cancel", PadSign.Circle);
    }

    private void End(string button, FrameworkElement part)
    {
        time.Reset();
        left.End();
        right.End();
        Command(button, PadSign.Cross);
        Only(part);
    }

    /// <summary>Под кругами видна одна часть: подсказка или ход измерения. Итог занимает место кругов.</summary>
    private void Only(FrameworkElement part)
    {
        foreach (var other in new FrameworkElement[] { info, progress, results }) other.Visibility = other == part ? Visibility.Visible : Visibility.Collapsed;
        plots.Visibility = part == results ? Visibility.Collapsed : Visibility.Visible;
        // Подсказка при измерении остаётся на месте невидимой: иначе круги меняли бы размер.
        if (part == progress) info.Visibility = Visibility.Visible;
        info.Opacity = part == info ? 1 : 0;
    }
}
