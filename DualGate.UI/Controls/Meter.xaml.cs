using System.Diagnostics;
using DualGate.Services;
using Microsoft.UI.Xaml.Controls;

namespace DualGate.Controls;

/// <summary>
/// Полоса для живых показаний, растёт от нуля в сторону знака. Конец плавно догоняет значение, начало стоит на месте.
/// ProgressBar для этого не годится: он сдвигает полосу целиком, и при уменьшении она отрывается от начала.
/// </summary>
public sealed partial class Meter : UserControl
{
    /// <summary>За это время (секунды) проходится примерно две трети пути до значения.</summary>
    private const double Smoothing = 0.05;

    private double value, shown;
    // CompositionTarget.Rendering здесь вдвое дороже: он заставляет перерисовывать окно на каждый кадр монитора.
    private readonly UiTimer timer;
    private readonly Stopwatch time = new();

    public Meter()
    {
        InitializeComponent();
        timer = new UiTimer(TimeSpan.FromMilliseconds(1000 / 60.0), OnFrame);
        SizeChanged += (_, _) => Place();
        Unloaded += (_, _) =>
        {
            timer.Stop();
            shown = value;
            Place();
        };
    }

    public double Minimum { get; set; }
    public double Maximum { get; set; } = 100;

    public double Value
    {
        get => value;
        set
        {
            value = Math.Clamp(value, Minimum, Maximum);
            if (value == this.value) return;
            this.value = value;
            if (!IsLoaded)
            {
                shown = value;
                Place();
            }
            else if (!timer.IsRunning)
            {
                time.Restart();
                timer.Start();
            }
        }
    }

    private void OnFrame()
    {
        double seconds = time.Elapsed.TotalSeconds;
        time.Restart();
        shown += (value - shown) * (1 - Math.Exp(-seconds / Smoothing));
        // Ближе полупикселя разницы не видно.
        if (Math.Abs(value - shown) * ActualWidth <= (Maximum - Minimum) / 2)
        {
            shown = value;
            timer.Stop();
        }
        Place();
    }

    private void Place()
    {
        double pixels = ActualWidth / (Maximum - Minimum);
        Bar.Width = Math.Abs(shown) * pixels;
        Shift.X = (Math.Min(shown, 0) - Minimum) * pixels;
    }
}
