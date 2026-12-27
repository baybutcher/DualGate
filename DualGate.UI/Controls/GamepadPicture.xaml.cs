using DualGate.Services;
using DualGate.Views;
using DS4Windows;
using DS4Windows.InputDevices;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace DualGate.Controls;

/// <summary>Рисунок геймпада, на котором видно нажатое: кнопки, ход курков и стиков, пальцы на тачпаде, цвет подсветки.</summary>
public sealed partial class GamepadPicture : UserControl
{
    private const double StickTravel = 13;

    private Color light;
    private PadLayout layout;
    /// <summary>Сдвиг стиков от места, где они нарисованы в разметке.</summary>
    private double leftX, leftY, rightX, rightY;
    private PadModel model;
    private readonly StickCircle leftCircle, rightCircle;
    private readonly TriggerPicture leftTrigger, rightTrigger;
    /// <summary>Детали, которые подсвечиваются: у каждого рисунка свои.</summary>
    private readonly (DS4Controls Control, Func<DS4State, bool> Pressed, Shape[] Shapes)[] parts;

    public GamepadPicture()
    {
        InitializeComponent();
        leftCircle = new StickCircle(LeftRing, LeftReached, 222, 238);
        leftTrigger = new TriggerPicture(L2Shape, L2Dark, L2Edge, L2Scale, L2Lit, L2Text, false);
        rightTrigger = new TriggerPicture(R2Shape, R2Dark, R2Edge, R2Scale, R2Lit, R2Text, true);
        rightCircle = new StickCircle(RightRing, RightReached, 378, 238);
        parts =
        [
            (DS4Controls.Cross, s => s.Cross, [Cross, SenseCross, ShockCross]),
            (DS4Controls.Circle, s => s.Circle, [Circle, SenseCircle, ShockCircle]),
            (DS4Controls.Square, s => s.Square, [Square, SenseSquare, ShockSquare]),
            (DS4Controls.Triangle, s => s.Triangle, [Triangle, SenseTriangle, ShockTriangle]),
            (DS4Controls.DpadUp, s => s.DpadUp, [Up, SenseUp, ShockUp]),
            (DS4Controls.DpadRight, s => s.DpadRight, [Right, SenseRight, ShockRight]),
            (DS4Controls.DpadDown, s => s.DpadDown, [Down, SenseDown, ShockDown]),
            (DS4Controls.DpadLeft, s => s.DpadLeft, [Left, SenseLeft, ShockLeft]),
            (DS4Controls.L1, s => s.L1, [L1, SenseL1, ShockL1]),
            (DS4Controls.R1, s => s.R1, [R1, SenseR1, ShockR1]),
            (DS4Controls.L3, s => s.L3, [L3]),
            (DS4Controls.R3, s => s.R3, [R3]),
            (DS4Controls.Share, s => s.Share, [XboxView, SwitchMinus, SenseShare, ShockShare]),
            (DS4Controls.Options, s => s.Options, [XboxMenu, SwitchPlus, SenseOptions, ShockOptions]),
            (DS4Controls.PS, s => s.PS, [XboxHome, SwitchHome, SensePS, ShockPS]),
            (DS4Controls.Mute, s => s.Mute, [SenseMute]),
            (DS4Controls.FnL, s => s.FnL, [EdgeFnL]),
            (DS4Controls.FnR, s => s.FnR, [EdgeFnR]),
            (DS4Controls.BLP, s => s.BLP, [EdgePaddleL]),
            (DS4Controls.BRP, s => s.BRP, [EdgePaddleR]),
            // У геймпада PlayStation этой кнопки нет: вместо неё — нажатие тачпада.
            (DS4Controls.Capture, s => s.Capture || s.TouchButton, [XboxShare, SwitchCapture]),
        ];
        Model = PadModel.DualShock4;
    }

    /// <summary>Какой геймпад рисовать.</summary>
    public PadModel Model
    {
        get => model;
        set
        {
            model = value;
            layout = PadLayout.Of(value);
            bool ps = value.IsPlayStation(), shock = value == PadModel.DualShock4, nintendo = value == PadModel.Switch;
            static Visibility On(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
            ShockArt.Visibility = On(shock);
            SenseArt.Visibility = On(ps && !shock);
            SwitchBody.Visibility = SwitchCenter.Visibility = On(nintendo);
            XboxBody.Visibility = XboxCenter.Visibility = On(!ps && !nintendo);
            LeftBumper.Visibility = RightBumper.Visibility = DPad.Visibility = Face.Visibility = On(!ps);
            leftTrigger.Outline = rightTrigger.Outline = layout.TriggerShape;
            Board.Height = StaticHeight;
            Paint(ps, value == PadModel.DualSenseEdge);

            (leftX, leftY) = (layout.LeftStick.X - 222, layout.LeftStick.Y - 238);
            (rightX, rightY) = (layout.RightStick.X - 378, layout.RightStick.Y - 238);
            (LeftRingMove.X, LeftRingMove.Y) = (LeftReachedMove.X, LeftReachedMove.Y) = (LeftMove.X, LeftMove.Y) = (leftX, leftY);
            (RightRingMove.X, RightRingMove.Y) = (RightReachedMove.X, RightReachedMove.Y) = (RightMove.X, RightMove.Y) = (rightX, rightY);
            static void Place(UIElement element, double x, double y)
            {
                Canvas.SetLeft(element, x);
                Canvas.SetTop(element, y);
            }
            Place(LeftBase, 184 + leftX, 200 + leftY);
            Place(LeftInfo, 222 + leftX, 238 + leftY);
            Place(RightBase, 340 + rightX, 200 + rightY);
            Place(RightInfo, 378 + rightX, 238 + rightY);

            // Цвета букв — только у Xbox.
            void Letter(TextBlock block, DS4Controls control, Color color)
            {
                block.Text = value.NameOf(control);
                if (value == PadModel.Xbox) block.Foreground = new SolidColorBrush(color);
                else block.ClearValue(TextBlock.ForegroundProperty);
            }
            Letter(TopLetter, DS4Controls.Triangle, Color.FromArgb(255, 233, 185, 60));
            Letter(RightLetter, DS4Controls.Circle, Color.FromArgb(255, 236, 95, 103));
            Letter(BottomLetter, DS4Controls.Cross, Color.FromArgb(255, 108, 190, 90));
            Letter(LeftLetter, DS4Controls.Square, Color.FromArgb(255, 90, 150, 235));
        }
    }

    /// <summary>Цвета корпуса: геймпады PlayStation — как настоящие, остальные — контуром в цветах темы.</summary>
    private void Paint(bool ps, bool edge)
    {
        EdgeKeys.Visibility = EdgeDots.Visibility = EdgeStops.Visibility = edge ? Visibility.Visible : Visibility.Collapsed;
        Sticks.RequestedTheme = ps ? ElementTheme.Dark : ElementTheme.Default;
        LeftInfo.Plate = RightInfo.Plate = ps;

        Brush Of(string key) => (Brush)Resources[key];
        void Tint(string key, uint white, uint black) => ((SolidColorBrush)Of(key)).Color = Rgb(edge ? black : white);
        Tint("SenseKey", 0xF1F2F5, 0x1D1E22);
        Tint("SenseKeyLine", 0xA6ABB7, 0x6B6E76);
        Tint("SenseMark", 0x7D828E, 0xD5D7DC);
        Tint("SenseTouch", 0xF1F2F5, 0x17181B);
        Tint("SenseTouchLine", 0xA6ABB7, 0x6B6E76);

        Brush fill = !ps ? null : Of(model == PadModel.DualShock4 ? "ShockKey" : "SenseBumper"), line = !ps ? null : Of(model == PadModel.DualShock4 ? "ShockLine" : "SenseBumperLine");
        foreach (var trigger in new[] { leftTrigger, rightTrigger }) trigger.Paint(fill, line, ps ? Of("Pressed") : new SolidColorBrush(Colors.Black));
    }

    private static Color Rgb(uint value) => Color.FromArgb(255, (byte)(value >> 16), (byte)(value >> 8), (byte)value);

    /// <summary>Неподвижный рисунок для профиля: без показаний, делений вокруг стиков, подсветки и того, что нельзя назначить.</summary>
    /// <param name="share">Нарисовать кнопку Share: она есть у Xbox Series, но не у Xbox 360.</param>
    public void MakeStatic(bool share = false)
    {
        IsHitTestVisible = false;
        XboxShareGroup.Visibility = share ? Visibility.Visible : Visibility.Collapsed;
        LeftRing.Visibility = LeftReached.Visibility = RightRing.Visibility = RightReached.Visibility = Visibility.Collapsed;
        EdgeStops.Opacity = 0;
        leftTrigger.Hold();
        rightTrigger.Hold();
    }

    public const double StaticWidth = 520;
    /// <summary>Высота неподвижного рисунка этой модели.</summary>
    public double StaticHeight => layout.Bottom - BoardTop;
    private const double BoardLeft = 40, BoardTop = 26;

    /// <summary>Место элемента на неподвижном рисунке.</summary>
    public Rect Spot(DS4Controls control) => OnBoard(layout.Of(control));

    /// <summary>Тачпад целиком на неподвижном рисунке.</summary>
    public Rect TouchpadSpot => OnBoard(layout.Touchpad);

    private static Rect OnBoard(Rect r) => new(r.X - BoardLeft, r.Y - BoardTop, r.Width, r.Height);

    /// <summary>Показывает один элемент нажатым, остальные — отпущенными.</summary>
    /// <param name="pad">Нажат тачпад целиком.</param>
    public void Highlight(DS4Controls control, bool pad = false)
    {
        Set(SensePad, pad);
        Set(ShockPad, pad);
        foreach (var (its, _, shapes) in parts)
            foreach (var shape in shapes) Set(shape, its == control);
        leftTrigger.Show((byte)(control == DS4Controls.L2 ? 255 : 0));
        rightTrigger.Show((byte)(control == DS4Controls.R2 ? 255 : 0));

        // Направление стика — сам стик, сдвинутый в эту сторону.
        static double Way(bool minus, bool plus) => minus ? -StickTravel : plus ? StickTravel : 0;
        double left = Way(control == DS4Controls.LXNeg, control == DS4Controls.LXPos), up = Way(control == DS4Controls.LYNeg, control == DS4Controls.LYPos);
        (LeftMove.X, LeftMove.Y) = (leftX + left, leftY + up);
        if (left != 0 || up != 0) Set(L3, true);
        left = Way(control == DS4Controls.RXNeg, control == DS4Controls.RXPos);
        up = Way(control == DS4Controls.RYNeg, control == DS4Controls.RYPos);
        (RightMove.X, RightMove.Y) = (rightX + left, rightY + up);
        if (left != 0 || up != 0) Set(R3, true);

        bool zone = control is DS4Controls.TouchUpper or DS4Controls.TouchLeft or DS4Controls.TouchMulti or DS4Controls.TouchRight;
        Zone.Visibility = zone ? Visibility.Visible : Visibility.Collapsed;
        if (!zone) return;
        var spot = layout.Of(control);
        Canvas.SetLeft(Zone, spot.X);
        Canvas.SetTop(Zone, spot.Y);
        (Zone.Width, Zone.Height) = (spot.Width, spot.Height);
    }

    /// <summary>Забывает пройденные круги стиков.</summary>
    public void Reset()
    {
        leftCircle.Reset();
        rightCircle.Reset();
    }

    public void Show(TestFrame frame)
    {
        var s = frame.Raw;
        foreach (var (_, pressed, shapes) in parts)
        {
            bool on = pressed(s);
            foreach (var shape in shapes) Set(shape, on);
        }
        Set(SensePad, s.TouchButton);
        Set(ShockPad, s.TouchButton);
        leftTrigger.Show(s.L2);
        rightTrigger.Show(s.R2);
        var (leftStop, rightStop) = frame.Device is DualSenseDevice sense ? sense.TriggerStops : default;
        (LeftStop.Y, RightStop.Y) = (StopY(leftStop), StopY(rightStop));
        (LeftMove.X, LeftMove.Y) = (leftX + TestFrame.Axis(s.LX) * StickTravel, leftY + TestFrame.Axis(s.LY) * StickTravel);
        (RightMove.X, RightMove.Y) = (rightX + TestFrame.Axis(s.RX) * StickTravel, rightY + TestFrame.Axis(s.RY) * StickTravel);
        leftCircle.Show(s.LX, s.LY);
        rightCircle.Show(s.RX, s.RY);
        LeftInfo.Show(s.LX, s.LY);
        RightInfo.Show(s.RX, s.RY);
        Finger(Finger0, s.TrackPadTouch0, frame);
        Finger(Finger1, s.TrackPadTouch1, frame);

        var color = Bright(frame.Device.LightBarColor);
        if (SenseLight.Stroke is null || color != light) SenseLight.Stroke = ShockLight.Stroke = new SolidColorBrush(light = color);
    }

    /// <summary>Сдвиг ползунка: 0 — полный ход, сверху, 2 — короткий, снизу.</summary>
    private static double StopY(int stop) => Math.Min(stop, 2) * 13;

    // На рисунке важен оттенок: приглушённая подсветка слилась бы с корпусом. Чёрный — выключена.
    private static Color Bright(DS4Color color)
    {
        int max = Math.Max(color.red, Math.Max(color.green, color.blue));
        if (max == 0) return color.ToUi();
        return Color.FromArgb(255, (byte)(color.red * 255 / max), (byte)(color.green * 255 / max), (byte)(color.blue * 255 / max));
    }

    private static void Set(Shape part, bool on)
    {
        double value = on ? 1 : 0;
        if (part.Opacity != value) part.Opacity = value;
    }

    private void Finger(Ellipse dot, DS4State.TrackPadTouch touch, TestFrame frame)
    {
        bool shown = touch.IsActive && layout.Touchpad.Width > 0; // у Xbox и Switch тачпада нет
        dot.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        if (!shown) return;
        var place = layout.Touch(Math.Clamp(touch.X / frame.PadWidth, 0, 1), Math.Clamp(touch.Y / frame.PadHeight, 0, 1));
        Canvas.SetLeft(dot, place.X - dot.Width / 2);
        Canvas.SetTop(dot, place.Y - dot.Height / 2);
    }
}
