using System.Numerics;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Media.Imaging;

namespace DualGate.Controls;

/// <summary>
/// Треугольники и линии в обычную картинку. У каждого пикселя помнится глубина, поэтому дальнее
/// не проступает сквозь ближнее, в каком бы порядке ни рисовали.
/// </summary>
internal sealed class DepthPainter(int width, int height)
{
    private readonly float[] depth = new float[width * height];
    private readonly byte[] gray = new byte[width * height], ink = new byte[width * height], inkGray = new byte[width * height];
    private readonly byte[] bytes = new byte[width * height * 4];

    public int Width => width;
    public int Height => height;
    public WriteableBitmap Bitmap { get; } = new(width, height);

    public void Clear()
    {
        Array.Clear(depth);
        Array.Clear(ink);
    }

    public void Present()
    {
        for (int i = 0, at = 0; i < depth.Length; i++, at += 4)
        {
            // Щель в один пиксель на стыке деталей.
            if (depth[i] == 0 && i >= width && i < depth.Length - width
                && (depth[i - 1] > 0 && depth[i + 1] > 0 || depth[i - width] > 0 && depth[i + width] > 0))
            {
                int from = depth[i - 1] > 0 && depth[i + 1] > 0 ? i - 1 : i - width;
                (depth[i], gray[i]) = (depth[from], gray[from]);
            }
            int part = ink[i], line = inkGray[i], value, alpha;
            if (depth[i] > 0) (value, alpha) = (gray[i] + (line - gray[i]) * part / 255, 255);
            else (value, alpha) = (line * part / 255, part);
            bytes[at] = bytes[at + 1] = bytes[at + 2] = (byte)value;
            bytes[at + 3] = (byte)alpha;
        }
        bytes.CopyTo(Bitmap.PixelBuffer);
        Bitmap.Invalidate();
    }

    /// <summary>Треугольник. Z точки — близость к камере (больше — ближе), яркости углов плавно переходят одна в другую.</summary>
    public void Fill(Vector3 a, Vector3 b, Vector3 c, float grayA, float grayB, float grayC)
    {
        // Двойная точность: у тонких треугольников ошибка глубины иначе больше зазора между деталями.
        double abX = (double)b.X - a.X, abY = (double)b.Y - a.Y, acX = (double)c.X - a.X, acY = (double)c.Y - a.Y, area = abX * acY - abY * acX;
        if (Math.Abs(area) < 1e-4) return;
        int top = Math.Max(0, (int)MathF.Ceiling(Math.Min(a.Y, Math.Min(b.Y, c.Y)) - 0.5f));
        int bottom = Math.Min(height - 1, (int)MathF.Floor(Math.Max(a.Y, Math.Max(b.Y, c.Y)) - 0.5f));
        // Глубина и яркость меняются по экрану линейно.
        double Slope(float va, float vb, float vc) => (((double)vb - va) * acY - ((double)vc - va) * abY) / area;
        double Fall(float va, float vb, float vc) => (((double)vc - va) * abX - ((double)vb - va) * acX) / area;
        double nearX = Slope(a.Z, b.Z, c.Z), nearY = Fall(a.Z, b.Z, c.Z), grayX = Slope(grayA, grayB, grayC), grayY = Fall(grayA, grayB, grayC);
        float nearest = Math.Max(a.Z, Math.Max(b.Z, c.Z)), farthest = Math.Min(a.Z, Math.Min(b.Z, c.Z));

        for (int y = top; y <= bottom; y++)
        {
            float middle = y + 0.5f, left = float.MaxValue, right = float.MinValue;
            Cut(a, b);
            Cut(b, c);
            Cut(c, a);
            // Тонкий треугольник может пройти мимо середины строки: пересечений нет.
            if (left > right) continue;
            int from = Math.Max(0, (int)MathF.Ceiling(left - 0.5f)), to = Math.Min(width - 1, (int)MathF.Ceiling(right - 0.5f) - 1);
            double dx = from + 0.5 - a.X, dy = middle - (double)a.Y;
            double near = a.Z + dx * nearX + dy * nearY, tone = grayA + dx * grayX + dy * grayY;
            for (int at = y * width + from, end = y * width + to; at <= end; at++, near += nearX, tone += grayX)
            {
                float z = Math.Clamp((float)near, farthest, nearest);
                if (z <= depth[at]) continue;
                depth[at] = z;
                gray[at] = (byte)Math.Clamp(tone, 0, 255);
            }

            void Cut(Vector3 p, Vector3 q)
            {
                if (p.Y <= middle == q.Y <= middle) return;
                float x = p.X + (middle - p.Y) / (q.Y - p.Y) * (q.X - p.X);
                left = Math.Min(left, x);
                right = Math.Max(right, x);
            }
        }
    }

    /// <summary>Сглаженная линия. Видна там, где её не закрывает уже нарисованное.</summary>
    /// <param name="bias">Насколько линия ближе поверхности, на которой лежит.</param>
    public void Line(Vector3 a, Vector3 b, float thickness, float bias, float grayA, float grayB)
    {
        var along = new Vector2(b.X - a.X, b.Y - a.Y);
        float length = along.Length(), reach = thickness / 2 + 0.5f;
        if (length > 0.001f) along /= length;
        int top = Math.Max(0, (int)(Math.Min(a.Y, b.Y) - reach)), bottom = Math.Min(height - 1, (int)(Math.Max(a.Y, b.Y) + reach));
        int left = Math.Max(0, (int)(Math.Min(a.X, b.X) - reach)), right = Math.Min(width - 1, (int)(Math.Max(a.X, b.X) + reach));
        for (int y = top; y <= bottom; y++)
        {
            for (int x = left; x <= right; x++)
            {
                float dx = x + 0.5f - a.X, dy = y + 0.5f - a.Y, on = Math.Clamp(dx * along.X + dy * along.Y, 0, length);
                float offX = dx - on * along.X, offY = dy - on * along.Y, off = offX * offX + offY * offY;
                if (off >= reach * reach) continue;
                int at = y * width + x;
                float way = length > 0.001f ? on / length : 0;
                if (a.Z + way * (b.Z - a.Z) + bias < depth[at]) continue;
                byte part = (byte)(Math.Min(1, reach - MathF.Sqrt(off)) * 255);
                // Не складываем, а берём большее: иначе на стыках отрезков видны точки.
                if (part > ink[at]) (ink[at], inkGray[at]) = (part, (byte)Math.Clamp(grayA + way * (grayB - grayA), 0, 255));
            }
        }
    }
}
