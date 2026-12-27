using DS4Windows;
using Windows.Foundation;

namespace DualGate.Controls;

/// <summary>Где на рисунке что находится. Единицы — как у холста <see cref="GamepadPicture"/>.</summary>
internal sealed record PadLayout
{
    /// <summary>Середины стиков, крестовины и четырёх кнопок.</summary>
    public required Point LeftStick, RightStick, DPad, Face;
    /// <summary>От середины крестовины до середины стрелки; размер стрелки «вверх».</summary>
    public required double DPadStep;
    public required Size DPadKey;
    public required double FaceStep, FaceSize;
    /// <summary>Левые L1 и L2: правые — их отражение.</summary>
    public required Rect Bumper, Trigger;
    public required Rect Share, Options, Home;
    public Rect Capture;
    /// <summary>Тачпад; <see cref="Taper"/> — на сколько он снизу уже с каждой стороны.</summary>
    public Rect Touchpad;
    public double Taper;
    public required TriggerShape TriggerShape;
    /// <summary>Микрофон, а у Edge ещё левые лепесток и Fn (правые — их отражение).</summary>
    public Rect Mute, Paddle, Fn;
    /// <summary>Низ рисунка.</summary>
    public required double Bottom;

    public const double Center = 300;

    public static PadLayout Of(PadModel model) => model switch
    {
        PadModel.DualShock4 => dualShock,
        PadModel.DualSense => dualSense,
        PadModel.DualSenseEdge => dualSenseEdge,
        PadModel.Switch => nintendo,
        _ => xbox,
    };

    /// <summary>Место элемента; у направления стика — край стика с этой стороны.</summary>
    public Rect Of(DS4Controls control) => control switch
    {
        DS4Controls.Triangle => Key(Face, 0, -FaceStep, FaceSize, FaceSize),
        DS4Controls.Circle => Key(Face, FaceStep, 0, FaceSize, FaceSize),
        DS4Controls.Cross => Key(Face, 0, FaceStep, FaceSize, FaceSize),
        DS4Controls.Square => Key(Face, -FaceStep, 0, FaceSize, FaceSize),
        DS4Controls.DpadUp => Key(DPad, 0, -DPadStep, DPadKey.Width, DPadKey.Height),
        DS4Controls.DpadRight => Key(DPad, DPadStep, 0, DPadKey.Height, DPadKey.Width),
        DS4Controls.DpadDown => Key(DPad, 0, DPadStep, DPadKey.Width, DPadKey.Height),
        DS4Controls.DpadLeft => Key(DPad, -DPadStep, 0, DPadKey.Height, DPadKey.Width),
        DS4Controls.L1 => Bumper,
        DS4Controls.R1 => Mirror(Bumper),
        DS4Controls.L2 => Trigger,
        DS4Controls.R2 => Mirror(Trigger),
        DS4Controls.Share => Share,
        DS4Controls.Options => Options,
        DS4Controls.PS => Home,
        DS4Controls.Capture => Capture,
        DS4Controls.Mute => Mute,
        DS4Controls.BLP => Paddle,
        DS4Controls.BRP => Mirror(Paddle),
        DS4Controls.FnL => Fn,
        DS4Controls.FnR => Mirror(Fn),
        DS4Controls.L3 => Key(LeftStick, 0, 0, 40, 40),
        DS4Controls.LYNeg => Key(LeftStick, 0, -28, 28, 20),
        DS4Controls.LXPos => Key(LeftStick, 28, 0, 20, 28),
        DS4Controls.LYPos => Key(LeftStick, 0, 28, 28, 20),
        DS4Controls.LXNeg => Key(LeftStick, -28, 0, 20, 28),
        DS4Controls.R3 => Key(RightStick, 0, 0, 40, 40),
        DS4Controls.RYNeg => Key(RightStick, 0, -28, 28, 20),
        DS4Controls.RXPos => Key(RightStick, 28, 0, 20, 28),
        DS4Controls.RYPos => Key(RightStick, 0, 28, 28, 20),
        DS4Controls.RXNeg => Key(RightStick, -28, 0, 20, 28),
        DS4Controls.TouchUpper => Zone(0, 0, 1, UpperPart),
        DS4Controls.TouchLeft => Zone(0, UpperPart, 1 / 3.0, 1),
        DS4Controls.TouchMulti => Zone(1 / 3.0, UpperPart, 2 / 3.0, 1),
        DS4Controls.TouchRight => Zone(2 / 3.0, UpperPart, 1, 1),
        _ => default,
    };

    /// <summary>Точка тачпада: доли его ширины и высоты.</summary>
    public Point Touch(double x, double y)
    {
        const double edge = 4;
        double inset = edge + Taper * y;
        return new Point(Touchpad.X + inset + x * (Touchpad.Width - 2 * inset), Touchpad.Y + edge + y * (Touchpad.Height - 2 * edge));
    }

    /// <summary>Доля тачпада, занятая верхней частью.</summary>
    private const double UpperPart = 0.27;

    private Rect Zone(double left, double top, double right, double bottom)
    {
        double inset = Taper * (top + bottom) / 2, width = Touchpad.Width - 2 * inset;
        return new Rect(Touchpad.X + inset + left * width, Touchpad.Y + top * Touchpad.Height, (right - left) * width, (bottom - top) * Touchpad.Height);
    }

    private static Rect Key(Point center, double x, double y, double width, double height) =>
        new(center.X + x - width / 2, center.Y + y - height / 2, width, height);

    private static Rect Mirror(Rect left) => new(2 * Center - left.Right, left.Y, left.Width, left.Height);

    private static readonly PadLayout dualShock = new()
    {
        LeftStick = new(225.6, 246.6), RightStick = new(374.4, 246.6), DPad = new(155.1, 182.5), Face = new(445.4, 183.2),
        DPadStep = 21.7, DPadKey = new(27, 33), FaceStep = 34.3, FaceSize = 30,
        Bumper = new(125.7, 92, 60, 17), Trigger = new(128, 38, 55, 50),
        Share = new(197.5, 122.5, 15, 28), Options = new(387.6, 122.5, 15, 28), Home = new(286, 233.8, 28, 28),
        Touchpad = new(225.5, 109.3, 149.2, 86.7),
        TriggerShape = TriggerShape.DualShock4, Bottom = 394,
    };

    private static readonly PadLayout dualSense = new()
    {
        LeftStick = new(213.2, 248), RightStick = new(386.2, 248), DPad = new(140.6, 176.2), Face = new(457.8, 176.4),
        DPadStep = 26, DPadKey = new(29, 37), FaceStep = 29.4, FaceSize = 29.4,
        Bumper = new(116.9, 82, 62.5, 20), Trigger = new(121.8, 28, 53, 48),
        Share = new(171.5, 107.5, 15.5, 26), Options = new(414.2, 107.5, 15.5, 26), Home = new(281, 226, 38, 32),
        Touchpad = new(200, 88, 201, 104), Taper = 12,
        TriggerShape = TriggerShape.DualSense, Bottom = 400, Mute = new(283, 266, 34, 16),
    };

    private static readonly PadLayout dualSenseEdge = dualSense with { Bottom = 416, Paddle = new(169, 338, 117, 55), Fn = new(246, 376, 46, 34) };

    private static readonly PadLayout xbox = new()
    {
        LeftStick = new(148, 160), RightStick = new(378, 238), DPad = new(222, 238), Face = new(452, 160),
        DPadStep = 22.1, DPadKey = new(24.6, 31.2), FaceStep = 33, FaceSize = 34,
        Bumper = new(114, 80, 70, 28), Trigger = new(114, 44, 70, 36),
        Share = new(256, 140, 24, 24), Options = new(320, 140, 24, 24), Home = new(282, 98, 36, 36), Capture = new(283, 166, 34, 18),
        TriggerShape = TriggerShape.Xbox, Bottom = 380,
    };

    private static readonly PadLayout nintendo = xbox with
    {
        Share = new(232, 108, 24, 24), Options = new(344, 108, 24, 24), Home = new(319, 141, 26, 26), Capture = new(256, 142, 24, 24),
    };
}
