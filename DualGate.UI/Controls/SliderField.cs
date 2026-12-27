using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.Globalization.NumberFormatting;

namespace DualGate.Controls;

/// <summary>Число: ползунок и рядом поле для точного ввода либо просто значение.</summary>
public sealed partial class SliderField : UserControl
{
    public static readonly DependencyProperty ValueProperty = Register(nameof(Value), 0);
    public static readonly DependencyProperty MinimumProperty = Register(nameof(Minimum), 0);
    public static readonly DependencyProperty MaximumProperty = Register(nameof(Maximum), 100);
    public static readonly DependencyProperty StepProperty = Register(nameof(Step), 1);

    private static DependencyProperty Register(string name, double value) => DependencyProperty.Register(
        name, typeof(double), typeof(SliderField), new PropertyMetadata(value, (d, e) => ((SliderField)d).OnChanged(e)));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double Minimum { get => (double)GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }
    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public double Step { get => (double)GetValue(StepProperty); set => SetValue(StepProperty, value); }

    /// <summary>false — вместо поля ввода просто число.</summary>
    public bool Editable
    {
        get => box.Visibility == Visibility.Visible;
        set
        {
            box.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            text.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
            slider.Width = value ? 160 : 220;
        }
    }

    public event Action<double> ValueChanged;

    private readonly Slider slider = new() { Width = 160, IsThumbToolTipEnabled = false, VerticalAlignment = VerticalAlignment.Center };
    private readonly DigitsBox box = new() { Width = 72, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Hidden };
    private readonly TextBlock text = new() { MinWidth = 36, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    private bool syncing;

    public SliderField()
    {
        IsTabStop = false;
        Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { slider, box, text } };
        slider.ValueChanged += (_, e) =>
        {
            if (!syncing) Value = Math.Round(e.NewValue, Digits(Step)); // без хвостов вроде 0,30000000000000004
        };
        box.ValueChanged += (_, e) =>
        {
            if (syncing) return;
            if (double.IsNaN(e.NewValue)) Sync(); // поле очистили — вернуть прежнее число
            else Value = e.NewValue;
        };
        Loaded += (_, _) =>
        {
            AutomationProperties.SetName(slider, AutomationProperties.GetName(this));
            AutomationProperties.SetName(box, AutomationProperties.GetName(this));
        };
        Sync();
    }

    private void OnChanged(DependencyPropertyChangedEventArgs e)
    {
        Sync();
        if (e.Property == ValueProperty) ValueChanged?.Invoke(Value);
    }

    private void Sync()
    {
        syncing = true;
        (slider.Minimum, slider.Maximum, slider.StepFrequency, slider.SmallChange, slider.LargeChange) = (Minimum, Maximum, Step, Step, Step * 10);
        (box.Minimum, box.Maximum, box.SmallChange, box.LargeChange) = (Minimum, Maximum, Step, Step * 10);
        if (box.NumberFormatter is not DecimalFormatter { NumberRounder: IncrementNumberRounder rounder } || rounder.Increment != Increment(Step))
            box.NumberFormatter = Formatter(Step);
        slider.Value = Value;
        box.Value = Value;
        text.Text = Value.ToString("F" + Digits(Step), CultureInfo.InvariantCulture); // знаков всегда поровну, чтобы число не прыгало
        syncing = false;
    }

    // Шаг из разметки приходит неточным (0,00999…), поэтому логарифм округляем.
    public static int Digits(double step) => step >= 1 ? 0 : (int)Math.Ceiling(Math.Round(-Math.Log10(step), 3));

    private static double Increment(double step) => Math.Pow(10, -Digits(step));

    /// <param name="fractionDigits">Сколько знаков после точки показывать всегда: 2 — «1.00».</param>
    /// <summary>Дробная часть всегда через точку. Знаков после неё — по шагу: иначе 0.1 превращается в 0.10000000149 после хранения во float.</summary>
    public static DecimalFormatter Formatter(double step, int fractionDigits = 0) => new(["en-US"], "US")
    {
        FractionDigits = fractionDigits,
        IsGrouped = false,
        NumberRounder = new IncrementNumberRounder { Increment = Increment(step) },
    };
}
