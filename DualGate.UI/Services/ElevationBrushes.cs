using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;

namespace DualGate.Services;

/// <summary>
/// Обход утечки WinUI: градиентная кисть с MappingMode=Absolute навсегда оставляет в памяти копию на каждый новый размер
/// элемента, а такими нарисованы рамки всех кнопок и полей (microsoft-ui-xaml #13344). С относительными координатами
/// копия одна. Убрать, когда исправление #13468 выйдет в Windows App SDK (в 2.7.2 его нет).
/// </summary>
public static class ElevationBrushes
{
    private const double ControlHeight = 32; // при обычной высоте рамка выглядит как прежде

    // Кисть и цвета её точек по порядку. null — акцентный цвет, он от темы не зависит.
    private static readonly (string Brush, string[] Colors)[] Brushes =
    [
        ("ControlElevationBorderBrush", ["ControlStrokeColorSecondary", "ControlStrokeColorDefault"]),
        ("AccentControlElevationBorderBrush", ["ControlStrokeColorOnAccentSecondary", "ControlStrokeColorOnAccentDefault"]),
        ("TextControlElevationBorderBrush", ["ControlStrongStrokeColorDefault", "ControlStrokeColorDefault"]),
        ("TextControlElevationBorderFocusedBrush", [null, "ControlStrokeColorDefault"]),
    ];

    /// <summary>Вызывать до первого окна.</summary>
    public static void Fix(ResourceDictionary resources)
    {
        foreach (var merged in resources.MergedDictionaries) Fix(merged);
        foreach (var theme in resources.ThemeDictionaries.Values.OfType<ResourceDictionary>())
        {
            foreach (var (key, colors) in Brushes)
            {
                if (!theme.TryGetValue(key, out object value) || value is not LinearGradientBrush { MappingMode: BrushMappingMode.Absolute } brush) continue;
                Fix(brush);
                // Кисть, взятая из словаря неактивной темы, получает цвета активной.
                for (int i = 0; i < Math.Min(colors.Length, brush.GradientStops.Count); i++)
                    if (colors[i] is not null && theme.TryGetValue(colors[i], out object color)) brush.GradientStops[i].Color = (Color)color;
            }
        }
    }

    private static void Fix(LinearGradientBrush brush)
    {
        // Преобразование в этих кистях одно: отражение, которое переносит черту к нижнему краю.
        bool bottom = brush.RelativeTransform is not null;
        double Relative(double y) => bottom ? 1 - y / ControlHeight : y / ControlHeight;
        (brush.StartPoint, brush.EndPoint) = (new Point(0, Relative(brush.StartPoint.Y)), new Point(0, Relative(brush.EndPoint.Y)));
        brush.RelativeTransform = null;
        brush.MappingMode = BrushMappingMode.RelativeToBoundingBox;
    }
}
