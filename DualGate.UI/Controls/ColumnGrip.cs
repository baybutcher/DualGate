using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace DualGate.Controls;

/// <summary>Граница между столбцами таблицы: её тянут мышью, двойной щелчок возвращает обычную ширину.</summary>
public sealed partial class ColumnGrip : UserControl
{
    private double last;
    private bool dragging;

    /// <summary>Сдвиг в точках с прошлого раза.</summary>
    public event Action<double> Dragged;
    public event Action Released;
    public event Action Reset;

    public ColumnGrip()
    {
        Width = 12;
        HorizontalAlignment = HorizontalAlignment.Right;
        Margin = new Thickness(0, 0, -14, 0); // посередине промежутка между столбцами
        IsTabStop = false;
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);
        Content = new Grid
        {
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            Children =
            {
                new Border { Width = 1, Height = 16, Background = ThemeBrush.Get("ControlStrongStrokeColorDefaultBrush") },
            },
        };

        PointerPressed += (_, e) =>
        {
            dragging = CapturePointer(e.Pointer);
            last = e.GetCurrentPoint(null).Position.X;
            e.Handled = true;
        };
        PointerMoved += (_, e) =>
        {
            if (!dragging) return;
            double x = e.GetCurrentPoint(null).Position.X;
            Dragged?.Invoke(FlowDirection == FlowDirection.RightToLeft ? last - x : x - last);
            last = x;
        };
        PointerReleased += (_, e) => ReleasePointerCapture(e.Pointer);
        PointerCaptureLost += (_, _) =>
        {
            if (dragging) Released?.Invoke();
            dragging = false;
        };
        DoubleTapped += (_, _) => Reset?.Invoke();
    }
}
