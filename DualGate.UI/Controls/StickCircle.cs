using DualGate.Views;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace DualGate.Controls;

/// <summary>Деления вокруг стика: зеленеют там, где он дошёл до края.</summary>
internal sealed class StickCircle
{
    private const int Sectors = 72;
    private const double Inner = 40, Outer = 45, Edge = 0.75;

    private readonly bool[] reach = new bool[Sectors];
    private readonly GeometryGroup reached = new();
    private readonly double centerX, centerY;
    private int last = -1;

    public StickCircle(Path ring, Path reachedRing, double centerX, double centerY)
    {
        (this.centerX, this.centerY) = (centerX, centerY);
        var all = new GeometryGroup();
        for (int i = 0; i < Sectors; i++) all.Children.Add(Tick(i));
        ring.Data = all;
        reachedRing.Data = reached;
    }

    public void Reset()
    {
        Array.Clear(reach);
        reached.Children.Clear();
        last = -1;
    }

    public void Show(byte rawX, byte rawY)
    {
        double x = TestFrame.Axis(rawX), y = TestFrame.Axis(rawY);
        if (x * x + y * y >= Edge * Edge) Reach(x, y);
        else last = -1;
    }

    private void Reach(double x, double y)
    {
        int sector = (int)((Math.Atan2(y, x) + Math.PI) / (2 * Math.PI) * Sectors) % Sectors;
        // Быстро ведомый стик за кадр проходит несколько делений: промежуток тоже пройден.
        int from = last < 0 ? sector : last;
        int step = (sector - from + Sectors + Sectors / 2) % Sectors - Sectors / 2;
        if (Math.Abs(step) > Sectors / 4) step = 0;
        for (int i = 0; i <= Math.Abs(step); i++)
        {
            int next = (sector - Math.Sign(step) * i + Sectors) % Sectors;
            if (reach[next]) continue;
            reach[next] = true;
            reached.Children.Add(Tick(next));
        }
        last = sector;
    }

    private LineGeometry Tick(int sector)
    {
        double angle = (sector + 0.5) / Sectors * 2 * Math.PI - Math.PI;
        double x = Math.Cos(angle), y = Math.Sin(angle);
        return new LineGeometry
        {
            StartPoint = new Point(centerX + x * Inner, centerY + y * Inner),
            EndPoint = new Point(centerX + x * Outer, centerY + y * Outer),
        };
    }
}
