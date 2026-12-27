using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Windows.UI.ViewManagement;

namespace DualGate.Services;

/// <summary>Появление элементов. Анимацию ведёт сама Windows, поэтому она идёт ровно и тогда, когда окно занято.</summary>
public static class Motion
{
    private static readonly UISettings Settings = new();

    /// <summary>Не выключены ли анимации в Windows.</summary>
    public static bool Enabled => Settings.AnimationsEnabled;

    /// <summary>Элемент проступает и поднимается на своё место.</summary>
    public static void Appear(UIElement element, float offset, int milliseconds)
    {
        if (!Enabled) return;
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var ease = visual.Compositor.CreateCubicBezierEasingFunction(new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1));

        var opacity = visual.Compositor.CreateScalarKeyFrameAnimation();
        opacity.InsertKeyFrame(0, 0);
        opacity.InsertKeyFrame(1, 1, ease);
        opacity.Duration = TimeSpan.FromMilliseconds(milliseconds);
        visual.StartAnimation("Opacity", opacity);

        var move = visual.Compositor.CreateScalarKeyFrameAnimation();
        move.InsertKeyFrame(0, offset);
        move.InsertKeyFrame(1, 0, ease);
        move.Duration = opacity.Duration;
        visual.StartAnimation("Translation.Y", move);
    }
}
