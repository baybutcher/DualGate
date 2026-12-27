using DS4Windows;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace DualGate.Controls;

/// <summary>Рисунок мыши и экрана: на нём выбирают действие мыши, как на рисунке геймпада.</summary>
public sealed partial class MousePicture : UserControl
{
    public const double PictureWidth = 780, PictureHeight = 390;

    /// <summary>Что можно выбрать, чем нарисовано и где лежит. Позже в списке — выше на рисунке.</summary>
    public IReadOnlyList<(X360Controls Control, Shape Part, Rect Spot)> Parts { get; }

    public MousePicture()
    {
        InitializeComponent();
        IsHitTestVisible = false;
        static Rect Round(double x, double y) => new(x - 20, y - 20, 40, 40);
        Parts =
        [
            (X360Controls.LeftMouse, LeftPart, new Rect(126, 52, 50, 114)),
            (X360Controls.RightMouse, RightPart, new Rect(204, 52, 50, 114)),
            (X360Controls.WUP, WheelUpPart, new Rect(176, 56, 28, 27)),
            (X360Controls.MiddleMouse, WheelPart, new Rect(176, 83, 28, 54)),
            (X360Controls.WDOWN, WheelDownPart, new Rect(176, 137, 28, 27)),
            (X360Controls.FifthMouse, ForwardPart, new Rect(108, 174, 34, 34)),
            (X360Controls.FourthMouse, BackPart, new Rect(108, 209, 34, 34)),
            (X360Controls.MouseUp, MoveUp, Round(190, 22)),
            (X360Controls.MouseDown, MoveDown, Round(190, 318)),
            (X360Controls.MouseLeft, MoveLeft, Round(82, 170)),
            (X360Controls.MouseRight, MoveRight, Round(298, 170)),
            (X360Controls.AbsMouseUp, ScreenUp, Round(585, 95)),
            (X360Controls.AbsMouseDown, ScreenDown, Round(585, 227)),
            (X360Controls.AbsMouseLeft, ScreenLeft, Round(465, 161)),
            (X360Controls.AbsMouseRight, ScreenRight, Round(705, 161)),
        ];
    }

    /// <summary>Показывает выбранным одно действие, остальные — нет.</summary>
    public void Highlight(X360Controls? control)
    {
        foreach (var (its, part, _) in Parts) part.Opacity = its == control ? 1 : 0;
    }
}
