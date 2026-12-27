using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace DualGate.Services;

/// <summary>Значок трея с зарядом: число. Рисуется под размер значка, поэтому не расплывается.</summary>
public static class BatteryIcon
{
    private const int LowLevel = 20;

    /// <summary>Готовый значок. Освобождать через DestroyIcon.</summary>
    public static IntPtr Create(int size, int percent, bool charging, bool lightTaskbar)
    {
        using (var bitmap = Draw(size, percent, charging, lightTaskbar))
            return bitmap.GetHicon();
    }

    public static Bitmap Draw(int size, int percent, bool charging, bool lightTaskbar)
    {
        var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            using (var digits = new GraphicsPath())
            using (var family = new FontFamily("Segoe UI"))
            using (var brush = new SolidBrush(DigitColor(percent, charging, lightTaskbar)))
            {
                digits.AddString(percent.ToString(), family, (int)FontStyle.Bold, 100, PointF.Empty, StringFormat.GenericTypographic);
                var bounds = digits.GetBounds();
                float height = (float)Math.Round(size * 0.8);
                float scaleY = height / bounds.Height;
                float scaleX = Math.Min(scaleY, size / bounds.Width); // 100 сужается, но остаётся той же высоты
                using (var fit = new Matrix())
                {
                    fit.Translate((size - bounds.Width * scaleX) / 2, (float)Math.Floor((size - height) / 2));
                    fit.Scale(scaleX, scaleY);
                    fit.Translate(-bounds.X, -bounds.Y);
                    digits.Transform(fit);
                }
                g.FillPath(brush, digits);
            }
        }
        return bitmap;
    }

    // Обычный цвет — как у соседних значков. Разряжен — красный, на зарядке — голубой.
    private static Color DigitColor(int percent, bool charging, bool lightTaskbar)
    {
        if (charging) return lightTaskbar ? Color.FromArgb(0, 110, 220) : Color.FromArgb(0, 213, 255);
        if (percent <= LowLevel) return lightTaskbar ? Color.FromArgb(210, 30, 30) : Color.FromArgb(255, 90, 90);
        return lightTaskbar ? Color.Black : Color.White;
    }
}
