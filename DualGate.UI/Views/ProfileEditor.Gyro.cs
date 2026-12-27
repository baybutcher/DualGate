using DS4Windows;
using DS4Windows.InputDevices;
using DualGate.Controls;
using DualGate.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DualGate.Views;

/// <summary>Гироскоп: кнопки и руль, мышь, джойстик-мышь, свайпы.</summary>
public sealed partial class ProfileEditor
{
    private FrameworkElement BuildGyro()
    {
        var form = NewCards();
        Func<bool> Mode(int index) => () => settings.GyroOutModeIndex == index;
        string[] gyroAxes = Texts("Ui.Yaw", "Ui.Roll");

        form.Group();
        form.Choice("OutputMode", nameof(settings.GyroOutModeIndex), Texts("GyroControlsAccel", "Mouse", "MouseJoystick", "DirectionalSwipe", "Passthru"));
        int mode = settings.GyroOutModeIndex;
        ModelRead += () => mode = settings.GyroOutModeIndex;
        form.Changed += () =>
        {
            if (mode == settings.GyroOutModeIndex) return;
            mode = settings.GyroOutModeIndex;
            if (HasSlot) Host.Hub.touchPad[device]?.ResetToggleGyroModes();
        };
        GyroButtons(form, Mode(0), "GyroControls", () => Global.GyroControlsInf[device].triggers, v => Global.GyroControlsInf[device].triggers = v);
        GyroButtons(form, Mode(1), "GyroMouse", () => Global.SATriggers[device], v => Global.SATriggers[device] = v);
        GyroButtons(form, Mode(2), "GyroMouseStick", () => Global.SAMousestickTriggers[device], v => Global.SAMousestickTriggers[device] = v);
        GyroButtons(form, Mode(3), "GyroSwipe", () => Global.GyroSwipeInf[device].triggers, v => Global.GyroSwipeInf[device].triggers = v, toggle: false);

        // Кнопки и руль
        form.Group(null, Mode(0));
        foreach (var control in new[] { DS4Controls.GyroZNeg, DS4Controls.GyroZPos, DS4Controls.GyroXPos, DS4Controls.GyroXNeg }) Bind(form, control);

        bool Wheel() => settings.SASteeringWheelEmulationAxisIndex > 0;
        bool WheelSmooth() => Wheel() && settings.SASteeringWheelUseSmoothing;
        form.Group(null, Mode(0));
        form.Note(Loc.Get("Ui.WheelNote")).Choice("Ui.WheelSection", nameof(settings.SASteeringWheelEmulationAxisIndex),
        [
            Loc.Get("None"), "LS X", "LS Y", "RS X", "RS Y", "L2 + R2", "VJoy1 X", "VJoy1 Y", "VJoy1 Z", "VJoy2 X", "VJoy2 Y", "VJoy2 Z",
        ]);
        form.Choice("Ui.WheelRange", nameof(settings.SASteeringWheelEmulationRangeIndex),
            ["90", "180", "270", "360", "450", "720", "900", "1080", "1440"], Wheel);
        form.Note(Loc.Get("SASteeringWheelFuzzTooltip")).Number("Fuzz", nameof(settings.SASteeringWheelFuzz), 0, 100, 1, Wheel);
        form.Toggle("Ui.Smoothing", nameof(settings.SASteeringWheelUseSmoothing), Wheel);
        OneEuro(form, nameof(settings.SASteeringWheelSmoothMinCutoff), nameof(settings.SASteeringWheelSmoothBeta), WheelSmooth);
        form.Row(Loc.Get("Ui.WheelCalibration"), ActionButton("Ui.Calibrate", () => _ = CalibrateWheelAsync()), Wheel);

        // Мышь
        form.Group(null, Mode(1));
        form.Number("Sensitivity", nameof(settings.GyroSensitivity), 0, 500, 5);
        form.Number("Ui.VerticalScalePercent", nameof(settings.GyroVertScale), 0, 400, 5);
        form.Note(Loc.Get("Ui.XAxisNote")).Choice("Ui.XAxis", nameof(settings.GyroMouseXAxis), gyroAxes);
        Invert(form, "GyroMouse");
        form.Group(null, Mode(1));
        form.Note(Loc.Get("Ui.GyroDeadZoneNote")).Number("DeadZone", nameof(settings.GyroMouseDeadZone), 0, 1000);
        form.Note(Loc.Get("TouchpadMinThresholdTooltip")).Number("Ui.MinThreshold", nameof(settings.GyroMouseMinThreshold), 1, 40, 0.1);
        form.Note(Loc.Get("Ui.GyroJitterNote")).Toggle("Ui.Jitter", nameof(settings.GyroMouseJitterCompensation));
        Smoothing(form, "GyroMouse");

        // Стик, как мышь
        const string p = "GyroMouseStick";
        form.Group(null, Mode(2));
        StickOutput(form, p, () =>
        {
            form.Note(Loc.Get("Ui.XAxisNote")).Choice("Ui.XAxis", p + "XAxis", gyroAxes);
            Invert(form, p);
        });
        form.Group(null, Mode(2));
        form.Note(Loc.Get("Ui.GyroJitterNote")).Toggle("Ui.Jitter", p + "JitterCompensation");
        Smoothing(form, p);

        // Свайпы
        form.Group(null, Mode(3));
        Bind(form, DS4Controls.GyroSwipeUp, Loc.Get("Ui.SwipeUp"));
        Bind(form, DS4Controls.GyroSwipeDown, Loc.Get("Ui.SwipeDown"));
        Bind(form, DS4Controls.GyroSwipeLeft, Loc.Get("Ui.SwipeLeft"));
        Bind(form, DS4Controls.GyroSwipeRight, Loc.Get("Ui.SwipeRight"));
        form.Group(null, Mode(3));
        form.Note(Loc.Get("Ui.XAxisNote")).Choice("Ui.XAxis", nameof(settings.GyroSwipeXAxis), gyroAxes);
        form.Note(Loc.Get("Ui.SwipeSpeedNote")).Number("Ui.DeadZoneXSpeed", nameof(settings.GyroSwipeDeadZoneX), 0, 2000);
        form.Number("Ui.DeadZoneYSpeed", nameof(settings.GyroSwipeDeadZoneY), 0, 2000);
        form.Number("Ui.DelayTime", nameof(settings.GyroSwipeDelayTime), 0, 5000);

        form.Group();
        form.Note(Loc.Get("Ui.GyroCalibrationNote")).Row(Loc.Get("Ui.GyroCalibration"), ActionButton("Ui.Calibrate", CalibrateGyro));
        form.Note(Loc.Get("UseDs3PitchRollSimTooltip")).Toggle("UseDs3PitchRollSim", nameof(settings.UseDs3PitchRollSim),
            () => settings.UseDs3PitchRollSim || Controller is null or { DeviceType: InputDeviceType.DS3 });
        return Scroll(form.Root);
    }

    /// <summary>Какими кнопками включают гироскоп. Лишнее скрыто, пока кнопок нет или она одна.</summary>
    private void GyroButtons(Form form, Func<bool> mode, string p, Func<string> read, Action<string> write, bool toggle = true)
    {
        int Count() => (read() ?? "").Split(',').Count(t => int.TryParse(t, out int id) && id != AlwaysOn);
        GyroTriggers(form, read, write, mode);
        form.Choice("Ui.EvalCondition", p + "EvalCondIndex", Texts("Ui.And", "Ui.Or"), () => mode() && Count() > 1);
        form.Note(Loc.Get("Ui.TurnsGyroNote")).Toggle("Ui.TurnsGyro", p + "Turns", () => mode() && (Count() > 0 || !Get<bool>(p + "Turns")));
        if (toggle) form.Note(Loc.Get("Ui.GyroToggleNote")).Toggle("Ui.GyroToggle", p + "Toggle", () => mode() && (Count() > 0 || Get<bool>(p + "Toggle")));
    }

    /// <summary>Как движение гироскопа или пальца отклоняет стик.</summary>
    private void StickOutput(Form form, string p, Action direction)
    {
        form.Choice("Ui.OutputStick", p + "OutputStick", Texts("None", "Ui.LeftStick", "Ui.RightStick"));
        form.Choice("Ui.OutputAxes", p + "OutputAxes", Texts("None", "Ui.AxesBoth", "Ui.AxesHorizontal", "Ui.AxesVertical"));
        direction();
        form.Note(Loc.Get("Ui.StickDeadZoneNote")).Number("DeadZone", p + "DeadZone", 0, 1000);
        form.Note(Loc.Get("Ui.StickMaxZoneNote")).Number("MaxZone", p + "MaxZone", 1, 10000);
        form.Note(Loc.Get("Ui.MinimumNote")).Number("Ui.MinimumX", p + "AntiDeadX", 0, 100);
        form.Number("Ui.MinimumY", p + "AntiDeadY", 0, 100);
        form.Number("Ui.VerticalScalePercent", p + "VertScale", 0, 400, 5);
        form.Toggle("Ui.LimitOutput", p + "MaxOutputEnabled");
        form.Number("Ui.MaxOutputPercent", p + "MaxOutput", 0, 100, 1, () => Get<bool>(p + "MaxOutputEnabled"));
    }

    private static void OneEuro(Form form, string cutoff, string beta, Func<bool> visible)
    {
        form.Note(Loc.Get("Ui.MinCutoffTip")).Number("Ui.MinCutoff", cutoff, 0.1, 5, 0.05, visible);
        form.Note(Loc.Get("Ui.BetaTip")).Number("Ui.Beta", beta, 0, 1, 0.01, visible);
    }

    private void Smoothing(Form form, string p)
    {
        bool On() => Get<bool>(p + "Smooth");
        form.Toggle("Ui.Smoothing", p + "Smooth");
        form.Choice("Ui.SmoothMethod", p + "SmoothMethodIndex", Texts("Ui.OneEuro", "Ui.WeightedAverage"), On);
        OneEuro(form, p + "OneEuroMinCutoff", p + "OneEuroBeta", () => On() && Get<int>(p + "SmoothMethodIndex") == 0);
        form.Number("Ui.SmoothWeight", p + "SmoothWeight", 0, 1, 0.01, () => On() && Get<int>(p + "SmoothMethodIndex") == 1);
    }

    private static Button ActionButton(string key, Action click)
    {
        var button = new Button { Content = Loc.Get(key) };
        button.Click += (_, _) => click();
        return button;
    }

    private void CalibrateGyro()
    {
        if (Controller is not { } d)
        {
            _ = Dialogs.MessageAsync(Window.DialogOwner, Loc.Get("Ui.ConnectedOnly"));
            return;
        }
        d.SixAxis.ResetContinuousCalibration();
        if (d.JointDeviceSlotNumber != DS4Device.DEFAULT_JOINT_SLOT_NUMBER)
            Host.Hub.DS4Controllers[d.JointDeviceSlotNumber]?.SixAxis.ResetContinuousCalibration();
        Host.Current.Notice(Loc.Get("Ui.Calibrating"));
    }

    private async Task CalibrateWheelAsync()
    {
        const string key = "Resources:SASteeringWheelEmulationCalibrate";
        if (Controller is not { } d)
        {
            await Dialogs.MessageAsync(Window.DialogOwner, Loc.Get(key + "NoControllerError"));
            return;
        }

        var (center, left, right) = (d.wheelCenterPoint, d.wheel90DegPointLeft, d.wheel90DegPointRight);
        d.WheelRecalibrateActiveState = 1;
        string text = string.Join("\n\n", new[] { "Instruction1", "Instruction2", "Instruction3", "Instruction" }.Select(s => Loc.Get(key + s)));
        if (await Dialogs.ConfirmAsync(Window.DialogOwner, text, Loc.Get(key), Loc.Get("Ui.Done"), Loc.Get("Cancel")))
        {
            d.WheelRecalibrateActiveState = 3; // принять
            return;
        }
        d.WheelRecalibrateActiveState = 4; // отменить
        d.wheelFullTurnCount = 0;
        (d.wheelCenterPoint, d.wheel90DegPointLeft, d.wheel90DegPointRight) = (center, left, right);
    }
}
