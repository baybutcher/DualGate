using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace DualGate.Controls;

/// <summary>
/// Контур левого курка и его наклон. Отпущенный курок — как нарисован; нажатый поворачивается
/// вокруг нижнего края от смотрящего: становится ниже, а дальний верх — уже.
/// </summary>
internal sealed class TriggerShape
{
    private const double RestAngle = 48, MaxAngle = 63, Narrow = 0.16;

    /// <summary>Начало и кривые Безье по три точки.</summary>
    private readonly Point[] points;
    private readonly double left, right, top, bottom, slope;

    /// <param name="slope">Наклон нижнего края: сколько он набирает вверх на единицу ширины.</param>
    private TriggerShape(double bottom, double slope, double scale, double moveX, double moveY, params (double X, double Y)[] points)
    {
        this.points = points.Select(p => new Point(p.X * scale + moveX, p.Y * scale + moveY)).ToArray();
        (this.bottom, this.slope) = (bottom, slope);
        (left, right) = (this.points.Min(p => p.X), this.points.Max(p => p.X));
        top = this.points.Max(p => Base(p.X) - p.Y);
    }

    public static readonly TriggerShape Xbox = new(81, 0.188, 1, 0, 0,
        (115.6, 81.0), (115.6, 58.6), (126.9, 35.9), (149.8, 31.0), (168.3, 27.1), (178.9, 35.1), (180.1, 48.4), (180.8, 55.1), (181.4, 61.8), (182.0, 68.5));

    /// <summary>Курок DualSense из dualsense-tester (MIT, daidr); у DualShock 4 он такой же, только на своём месте.</summary>
    private static TriggerShape PlayStation(double moveX, double moveY) => new(116.79 * 0.42 + moveY, 0, 0.42, moveX, moveY,
        (138, 116.79), (125.69, 116.79), (139.25, 5.87), (216.92, 5.87), (254.24, 5.87), (268.73, 116.79), (252.21, 116.79));

    public static readonly TriggerShape DualSense = PlayStation(65.5, 26), DualShock4 = PlayStation(73.8, 36);

    private double Base(double x) => bottom - (x - points[0].X) * slope;

    /// <param name="part">Нажатие, 0–1.</param>
    /// <param name="mirrored">Правый курок.</param>
    public PathGeometry At(double part, bool mirrored)
    {
        double angle = (RestAngle + part * (MaxAngle - RestAngle)) * Math.PI / 180, rest = RestAngle * Math.PI / 180;
        double height = Math.Cos(angle) / Math.Cos(rest), narrow = Narrow * (Math.Sin(angle) - Math.Sin(rest)), center = (left + right) / 2;
        Point Turn(Point p)
        {
            double up = Base(p.X) - p.Y, x = center + (p.X - center) * (1 - narrow * up / top);
            return new Point(mirrored ? 2 * PadLayout.Center - x : x, Base(p.X) - up * height);
        }
        var curve = new PolyBezierSegment();
        foreach (var point in points.Skip(1)) curve.Points.Add(Turn(point));
        return new PathGeometry { Figures = { new PathFigure { StartPoint = Turn(points[0]), IsClosed = true, Segments = { curve } } } };
    }
}
