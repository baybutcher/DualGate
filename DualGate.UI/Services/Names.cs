using DS4Windows;
using ActionType = DS4Windows.DS4ControlSettings.ActionType;

namespace DualGate.Services;

/// <summary>Подписи кнопок контроллера, клавиш и назначений на языке интерфейса.</summary>
public static class Names
{
    private static string Direction(string name, string side) => Loc.Format("Ui.Dir" + side, name);

    // ---- Кнопки настоящего контроллера ----

    public static string Of(DS4Controls control) => control switch
    {
        DS4Controls.DpadUp => Direction("D-pad", "Up"),
        DS4Controls.DpadDown => Direction("D-pad", "Down"),
        DS4Controls.DpadLeft => Direction("D-pad", "Left"),
        DS4Controls.DpadRight => Direction("D-pad", "Right"),
        DS4Controls.LYNeg => Direction("LS", "Up"),
        DS4Controls.LYPos => Direction("LS", "Down"),
        DS4Controls.LXNeg => Direction("LS", "Left"),
        DS4Controls.LXPos => Direction("LS", "Right"),
        DS4Controls.RYNeg => Direction("RS", "Up"),
        DS4Controls.RYPos => Direction("RS", "Down"),
        DS4Controls.RXNeg => Direction("RS", "Left"),
        DS4Controls.RXPos => Direction("RS", "Right"),
        DS4Controls.TouchLeft => Loc.Get("Ui.TouchLeft"),
        DS4Controls.TouchRight => Loc.Get("Ui.TouchRight"),
        DS4Controls.TouchMulti => Loc.Get("Ui.TouchMulti"),
        DS4Controls.TouchUpper => Loc.Get("Ui.TouchUpper"),
        DS4Controls.GyroZNeg => Loc.Get("Ui.TiltUp"),
        DS4Controls.GyroZPos => Loc.Get("Ui.TiltDown"),
        DS4Controls.GyroXPos => Loc.Get("Ui.TiltLeft"),
        DS4Controls.GyroXNeg => Loc.Get("Ui.TiltRight"),
        DS4Controls.SwipeUp => Loc.Get("Ui.SwipeUp"),
        DS4Controls.SwipeDown => Loc.Get("Ui.SwipeDown"),
        DS4Controls.SwipeLeft => Loc.Get("Ui.SwipeLeft"),
        DS4Controls.SwipeRight => Loc.Get("Ui.SwipeRight"),
        DS4Controls.TouchStarted => Loc.Get("Ui.TouchStarted"),
        DS4Controls.TouchEnded => Loc.Get("Ui.TouchEnded"),
        DS4Controls.L2FullPull => Loc.Format("Ui.FullPull", "L2"),
        DS4Controls.R2FullPull => Loc.Format("Ui.FullPull", "R2"),
        DS4Controls.LSOuter => Loc.Format("Ui.OuterRing", "LS"),
        DS4Controls.RSOuter => Loc.Format("Ui.OuterRing", "RS"),
        DS4Controls.GyroSwipeUp => $"{Loc.Get("Ui.Gyroscope")}: {Loc.Get("Ui.SwipeUp").ToLower(Loc.Culture)}",
        DS4Controls.GyroSwipeDown => $"{Loc.Get("Ui.Gyroscope")}: {Loc.Get("Ui.SwipeDown").ToLower(Loc.Culture)}",
        DS4Controls.GyroSwipeLeft => $"{Loc.Get("Ui.Gyroscope")}: {Loc.Get("Ui.SwipeLeft").ToLower(Loc.Culture)}",
        DS4Controls.GyroSwipeRight => $"{Loc.Get("Ui.Gyroscope")}: {Loc.Get("Ui.SwipeRight").ToLower(Loc.Culture)}",
        _ => Global.ds4inputNames.TryGetValue(control, out string name) ? name : control.ToString(),
    };

    // ---- Кнопки виртуального контроллера и мыши ----

    /// <summary>Виртуальный геймпад.</summary>
    public static string Of(OutContType type) => type switch
    {
        OutContType.X360 => "Xbox 360",
        OutContType.XboxOne => "Xbox One / Series",
        OutContType.DS4 => "DualShock 4",
        OutContType.DualSenseEdge => "DualSense Edge",
        OutContType.Switch2Pro => "Switch 2 Pro",
        _ => type.ToString(),
    };

    public static string Of(X360Controls control, OutContType type) => control switch
    {
        X360Controls.None => Loc.Get("Resources:Unassigned"),
        X360Controls.Unbound => Loc.Get("Unbound"),
        X360Controls.LYNeg => Direction("LS", "Up"),
        X360Controls.LYPos => Direction("LS", "Down"),
        X360Controls.LXNeg => Direction("LS", "Left"),
        X360Controls.LXPos => Direction("LS", "Right"),
        X360Controls.RYNeg => Direction("RS", "Up"),
        X360Controls.RYPos => Direction("RS", "Down"),
        X360Controls.RXNeg => Direction("RS", "Left"),
        X360Controls.RXPos => Direction("RS", "Right"),
        X360Controls.DpadUp => Direction("D-pad", "Up"),
        X360Controls.DpadDown => Direction("D-pad", "Down"),
        X360Controls.DpadLeft => Direction("D-pad", "Left"),
        X360Controls.DpadRight => Direction("D-pad", "Right"),
        X360Controls.TouchpadClick => Loc.Get("Ui.TouchpadClick"),
        X360Controls.LeftMouse => Mouse("Ui.LeftButton"),
        X360Controls.MiddleMouse => Mouse("Ui.MiddleButton"),
        X360Controls.RightMouse => Mouse("Ui.RightButton"),
        X360Controls.FourthMouse => Mouse("Ui.FourthButton"),
        X360Controls.FifthMouse => Mouse("Ui.FifthButton"),
        X360Controls.WUP => Mouse("Ui.WheelUp"),
        X360Controls.WDOWN => Mouse("Ui.WheelDown"),
        X360Controls.MouseUp => Mouse("Ui.MouseUp"),
        X360Controls.MouseDown => Mouse("Ui.MouseDown"),
        X360Controls.MouseLeft => Mouse("Ui.MouseLeft"),
        X360Controls.MouseRight => Mouse("Ui.MouseRight"),
        X360Controls.AbsMouseUp => Direction(Loc.Get("Ui.AbsMouse"), "Up"),
        X360Controls.AbsMouseDown => Direction(Loc.Get("Ui.AbsMouse"), "Down"),
        X360Controls.AbsMouseLeft => Direction(Loc.Get("Ui.AbsMouse"), "Left"),
        X360Controls.AbsMouseRight => Direction(Loc.Get("Ui.AbsMouse"), "Right"),
        _ when type == OutContType.Switch2Pro && OfSwitch(control) is { } name => name,
        X360Controls.Capture => "Share",
        X360Controls.Mute => Loc.Get("Ui.MicButton"),
        X360Controls.FnL => "Fn L",
        X360Controls.FnR => "Fn R",
        X360Controls.BLP => Loc.Get("Ui.PaddleLeft"),
        X360Controls.BRP => Loc.Get("Ui.PaddleRight"),
        _ when type.IsPlayStation() => Global.ds4DefaultNames.GetValueOrDefault(control, control.ToString()),
        X360Controls.LS or X360Controls.RS => Loc.Format("Ui.StickPress", control),
        _ => control.ToString(),
    };

    private static string OfSwitch(X360Controls control) => control switch
    {
        X360Controls.A => "B", X360Controls.B => "A", X360Controls.X => "Y", X360Controls.Y => "X",
        X360Controls.LB => "L", X360Controls.RB => "R", X360Controls.LT => "ZL", X360Controls.RT => "ZR",
        X360Controls.Back => "−", X360Controls.Start => "+", X360Controls.Guide => "Home",
        X360Controls.BLP => "GL", X360Controls.BRP => "GR", X360Controls.Mute => "C", X360Controls.Capture => "Capture",
        _ => null,
    };

    private static string Mouse(string key) => $"{Loc.Get("Ui.MouseButtons")}: {Loc.Get(key).ToLower(Loc.Culture)}";

    // ---- Клавиши ----

    public static string OfKey(int key) => key switch
    {
        0x10 or 0xA0 => "Shift",
        0xA1 => Loc.Format("Ui.RightKey", "Shift"),
        0x11 or 0xA2 => "Ctrl",
        0xA3 => Loc.Format("Ui.RightKey", "Ctrl"),
        0x12 or 0xA4 => "Alt",
        0xA5 => Loc.Format("Ui.RightKey", "Alt"),
        0x5B => "Win",
        0x5C => Loc.Format("Ui.RightKey", "Win"),
        0x08 => "Backspace",
        0x0D => "Enter",
        0x14 => "Caps Lock",
        0x1B => "Esc",
        0x20 => "Space",
        0x21 => "Page Up",
        0x22 => "Page Down",
        0x25 => Direction(Loc.Get("Ui.ArrowKey"), "Left"),
        0x26 => Direction(Loc.Get("Ui.ArrowKey"), "Up"),
        0x27 => Direction(Loc.Get("Ui.ArrowKey"), "Right"),
        0x28 => Direction(Loc.Get("Ui.ArrowKey"), "Down"),
        0x2C => "Print Screen",
        0x90 => "Num Lock",
        0x91 => "Scroll Lock",
        >= 0x30 and <= 0x39 => ((char)key).ToString(),
        >= 0x60 and <= 0x69 => $"Num {key - 0x60}",
        0x6A => "Num *",
        0x6B => "Num +",
        0x6D => "Num -",
        0x6E => "Num .",
        0x6F => "Num /",
        0xBA => ";",
        0xBB => "=",
        0xBC => ",",
        0xBD => "-",
        0xBE => ".",
        0xBF => "/",
        0xC0 => "`",
        0xDB => "[",
        0xDC => "\\",
        0xDD => "]",
        0xDE => "'",
        _ => KeyInterop.KeyFromVirtualKey(key) is var known and not Key.None ? known.ToString() : $"0x{key:X2}",
    };

    // ---- Назначения ----

    /// <summary>Кнопки, которые включают модификатор. Номер в списке — значение shiftTrigger ядра, 0 — не выбрано.</summary>
    public static IReadOnlyList<string> ShiftTriggers =>
    [
        Loc.Get("BindingWin.SelectShiftTrigger"),
        .. new[]
        {
            DS4Controls.Cross, DS4Controls.Circle, DS4Controls.Square, DS4Controls.Triangle, DS4Controls.Options, DS4Controls.Share,
            DS4Controls.DpadUp, DS4Controls.DpadDown, DS4Controls.DpadLeft, DS4Controls.DpadRight, DS4Controls.PS,
            DS4Controls.L1, DS4Controls.R1, DS4Controls.L2, DS4Controls.R2, DS4Controls.L3, DS4Controls.R3,
            DS4Controls.TouchLeft, DS4Controls.TouchUpper, DS4Controls.TouchMulti, DS4Controls.TouchRight,
            DS4Controls.GyroZNeg, DS4Controls.GyroZPos, DS4Controls.GyroXPos, DS4Controls.GyroXNeg,
        }.Select(Of),
        Loc.Get("Ui.FingerOnTouchpad"),
        .. new[]
        {
            DS4Controls.Mute, DS4Controls.FnL, DS4Controls.FnR, DS4Controls.BLP, DS4Controls.BRP,
            DS4Controls.Capture, DS4Controls.SideL, DS4Controls.SideR,
        }.Select(Of),
    ];

    /// <summary>Что делает кнопка: обычное назначение.</summary>
    public static string Binding(DS4ControlSettings setting, OutContType type) =>
        Describe(setting.actionType, setting.action, setting.keyType, setting.control, false, type);

    /// <summary>Что делает кнопка с модификатором; пусто, если не задано.</summary>
    public static string ShiftBinding(DS4ControlSettings setting, OutContType type)
    {
        if (setting.shiftActionType == ActionType.Default || setting.shiftTrigger <= 0) return "";
        string trigger = ShiftTriggers.ElementAtOrDefault(setting.shiftTrigger) ?? setting.shiftTrigger.ToString();
        return $"{trigger} + {Describe(setting.shiftActionType, setting.shiftAction, setting.shiftKeyType, setting.control, true, type)}";
    }

    public static string Describe(ActionType kind, ControlActionData action, DS4KeyType keyType, DS4Controls control, bool shift, OutContType type)
    {
        string text = kind switch
        {
            ActionType.Key => OfKey(action.actionKey),
            ActionType.Macro => Loc.Get("Ui.Macro"),
            ActionType.Button => Of(action.actionBtn, type),
            _ when shift => Loc.Get("Resources:FallBack"),
            _ => Of(Global.defaultButtonMapping[(int)control], type),
        };
        var marks = new List<string>();
        if (kind == ActionType.Key && keyType.HasFlag(DS4KeyType.Toggle)) marks.Add(Loc.Get("Toggle").ToLower(Loc.Culture));
        if (kind is ActionType.Key or ActionType.Macro && keyType.HasFlag(DS4KeyType.ScanCode)) marks.Add(Loc.Get("ScanCode").ToLower(Loc.Culture));
        return marks.Count > 0 ? $"{text} ({string.Join(", ", marks)})" : text;
    }
}
