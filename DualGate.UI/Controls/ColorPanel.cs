using System.Globalization;
using DualGate.Services;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI;

namespace DualGate.Controls;

/// <summary>Выбор цвета: полоса с цветом, пресеты, HEX, ползунки RGB и яркости.</summary>
public sealed partial class ColorPanel : UserControl
{
    private static readonly int[] Swatches = [0xFFD600, 0x0040FF, 0x00E5FF, 0x00FF60, 0xFF2D2D, 0xFF00B4, 0x8A2BE2, 0xFFFFFF, 0x000000];

    public static readonly DependencyProperty ColorProperty = DependencyProperty.Register(nameof(Color), typeof(Color),
        typeof(ColorPanel), new PropertyMetadata(Colors.Black, (d, _) => ((ColorPanel)d).OnColorSet()));

    private readonly SolidColorBrush sample = new(Colors.Black);
    private readonly Slider[] sliders = new Slider[4]; // красный, зелёный, синий, яркость
    private readonly TextBlock[] values = new TextBlock[4];
    private readonly TextBox hex = new() { MaxLength = 7, Width = 120, MinWidth = 0, IsSpellCheckEnabled = false, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly DispatcherTimer report = new() { Interval = TimeSpan.FromMilliseconds(40) };

    // Цвет держим как HSV: у чёрного и серого по RGB не узнать оттенок, и яркость не вернула бы прежний цвет.
    private double hue, saturation, value;
    private bool showing, pending;
    private Slider moved;

    /// <summary>Цвет выбрал пользователь. Приходит не чаще 25 раз в секунду, последний — всегда.</summary>
    public event Action<Color> Picked;

    public Color Color { get => (Color)GetValue(ColorProperty); set => SetValue(ColorProperty, value); }

    public ColorPanel()
    {
        MinWidth = 340;

        var swatches = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (int rgb in Swatches) swatches.Children.Add(Swatch(FromRgb(rgb)));
        var presets = Row(Loc.Get("Ui.ColorPresets"), swatches);
        presets.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        presets.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        presets.SizeChanged += (_, e) =>
        {
            // В узкой панели подпись и образцы в одну строку не помещаются.
            bool narrow = e.NewSize.Width < 460;
            Grid.SetRow(swatches, narrow ? 1 : 0);
            swatches.Margin = new Thickness(0, narrow ? 8 : 0, 0, 0);
            swatches.HorizontalAlignment = narrow ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        };
        AutomationProperties.SetName(hex, "HEX");

        var channels = new Grid { ColumnSpacing = 12, RowSpacing = 4 };
        channels.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        channels.ColumnDefinitions.Add(new ColumnDefinition());
        channels.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        string[] names = ["Ui.Red", "Ui.Green", "Ui.Blue", "Ui.Brightness"];
        for (int i = 0; i < 4; i++)
        {
            channels.RowDefinitions.Add(new RowDefinition());
            string name = Loc.Get(names[i]);
            var slider = sliders[i] = new Slider { Maximum = i < 3 ? 255 : 100, IsThumbToolTipEnabled = false, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(slider, name);
            slider.ValueChanged += (_, _) => OnMoved(slider);
            values[i] = new TextBlock { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            Place(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center }, i, 0);
            Place(slider, i, 1);
            Place(values[i], i, 2);
        }

        Content = new StackPanel
        {
            Spacing = 12,
            FlowDirection = FlowDirection.LeftToRight,
            Children =
            {
                new Border
                {
                    Height = 56,
                    CornerRadius = new CornerRadius(8),
                    Background = sample,
                    BorderBrush = ThemeBrush.Get("ControlStrokeColorDefaultBrush"),
                    BorderThickness = new Thickness(1),
                },
                presets,
                Row("HEX", hex),
                channels,
            },
        };

        hex.TextChanged += (_, _) => ReadHex();
        hex.GotFocus += (_, _) => hex.SelectAll();
        hex.LostFocus += (_, _) => CompleteHex();
        hex.KeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Enter) return;
            CompleteHex();
            hex.SelectAll();
            e.Handled = true;
        };
        report.Tick += (_, _) =>
        {
            if (pending) Report();
            else report.Stop();
        };
        Unloaded += (_, _) => Flush();
        Show(null);

        void Place(FrameworkElement element, int row, int column)
        {
            Grid.SetRow(element, row);
            Grid.SetColumn(element, column);
            channels.Children.Add(element);
        }
    }

    /// <summary>Сразу сообщить о цвете, который ещё ждёт своей очереди.</summary>
    public void Flush()
    {
        ReadSlider();
        report.Stop();
        if (pending) Report();
    }

    private static Grid Row(string text, FrameworkElement element) =>
        new() { Children = { new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center }, element } };

    private Button Swatch(Color color)
    {
        var brush = new SolidColorBrush(color);
        var button = new Button { Width = 28, Height = 28, MinWidth = 0, Padding = new Thickness(0), CornerRadius = new CornerRadius(14), Background = brush };
        foreach (string state in new[] { "PointerOver", "Pressed" }) button.Resources["ButtonBackground" + state] = brush;
        AutomationProperties.SetName(button, Hex(color));
        button.Click += (_, _) =>
        {
            SetRgb(color);
            Edited(null);
        };
        return button;
    }

    private Color Current => FromHsv(hue, saturation, value);

    // Цвет задали снаружи. Свой же цвет, вернувшийся через привязку, ничего не меняет.
    private void OnColorSet()
    {
        if (pending || Color == Current) return;
        SetRgb(Color);
        Show(null);
    }

    private void SetRgb(Color color)
    {
        double max = Math.Max(color.R, Math.Max(color.G, color.B)), min = Math.Min(color.R, Math.Min(color.G, color.B)), range = max - min;
        value = max / 255;
        if (max == 0) return; // чёрный: оттенок и насыщенность остаются прежними
        saturation = range / max;
        if (range == 0) return;
        double sector = max == color.R ? (color.G - color.B) / range
            : max == color.G ? (color.B - color.R) / range + 2
            : (color.R - color.G) / range + 4;
        hue = (sector * 60 + 360) % 360;
    }

    private static Color FromHsv(double h, double s, double v)
    {
        byte Channel(double n)
        {
            double k = (n + h / 60) % 6;
            return (byte)Math.Round(255 * (v - v * s * Math.Clamp(Math.Min(k, 4 - k), 0, 1)));
        }
        return Color.FromArgb(255, Channel(5), Channel(3), Channel(1));
    }

    /// <summary>Ввод закончен: недописанное значение возвращается к текущему цвету.</summary>
    private void CompleteHex()
    {
        ReadHex();
        FillHex();
    }

    private void ReadHex()
    {
        // TextChanged приходит с опозданием, поэтому свой текст отличаем от набранного по отметке: в ней последний учтённый текст.
        if (hex.Text == (string)hex.Tag) return;
        hex.Tag = hex.Text;
        string text = hex.Text.Trim().TrimStart('#');
        if (text.Length != 6 || !int.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int rgb)) return;
        SetRgb(Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        Edited(hex);
    }

    private void Edited(Control source)
    {
        Show(source);
        pending = true;
        if (report.IsEnabled) return;
        Report();
        report.Start();
    }

    private void Report()
    {
        pending = false;
        if (hex.FocusState == FocusState.Unfocused) FillHex();
        Color = Current;
        Picked?.Invoke(Color);
    }

    // Мышь присылает сдвиги чаще, чем рисуется окно. Пересчёт на каждый не успевал бы, и ползунок шёл бы рывками.
    private void OnMoved(Slider source)
    {
        if (showing) return;
        if (moved is null) CompositionTarget.Rendering += OnFrame;
        else if (moved != source) ReadSlider();
        moved = source;
    }

    private void OnFrame(object sender, object e) => ReadSlider();

    private void ReadSlider()
    {
        CompositionTarget.Rendering -= OnFrame;
        if (moved is not { } source) return;
        moved = null;
        if (source == sliders[3]) value = source.Value / 100;
        else SetRgb(Color.FromArgb(255, (byte)sliders[0].Value, (byte)sliders[1].Value, (byte)sliders[2].Value));
        Edited(source);
    }

    /// <summary>Обновляет всё, кроме элемента, которым сейчас меняют цвет. Поле HEX за ползунком идёт реже, вместе с <see cref="Report"/>.</summary>
    private void Show(Control source)
    {
        showing = true;
        var color = Current;
        sample.Color = color;
        double[] shown = [color.R, color.G, color.B, Math.Round(value * 100)];
        for (int i = 0; i < 4; i++)
        {
            if (source != sliders[i]) sliders[i].Value = shown[i];
            values[i].Text = shown[i].ToString(CultureInfo.InvariantCulture) + (i == 3 ? "%" : "");
        }
        if (source is null) FillHex();
        showing = false;
    }

    private void FillHex()
    {
        string text = Hex(Current);
        hex.Tag = text;
        hex.Text = text;
    }

    private static string Hex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    private static Color FromRgb(int rgb) => Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
}
