using DS4Windows;
using DualGate.Controls;
using DualGate.Services;
using DS4WinWPF.DS4Forms.ViewModels;
using Microsoft.UI.Xaml;

namespace DualGate.Views;

/// <summary>Стики, курки и наклон.</summary>
public sealed partial class ProfileEditor
{
    private FrameworkElement BuildSticks()
    {
        var table = new FormTable(Loc.Get("Ui.LeftStick"), Loc.Get("Ui.RightStick"));
        var link = Link(table,
            new Pair(() => settings, () => settings, "LS", "RS", LinkedStick),
            new Pair(() => leftAxial, () => rightAxial, "", "", LinkedAxial));
        BuildStick(table, 0, link);
        BuildStick(table, 1, link);
        return Scroll(table.Root);
    }

    // Режим вывода не связываем: Flick Stick нужен обычно только правому стику. Действие кольца и смещение у каждого свои.
    private static readonly string[] LinkedStick =
    [
        "DeadTypeIndex", "DeadZone", "MaxZone", "AntiDeadZone", "MaxOutput", "MaxOutputForce",
        "Sens", "VerticalScale", "OutputCurveIndex", "CustomCurve", "SquareStick", "SquareRoundness", "Rotation", "Fuzz",
        "AntiSnapback", "AntiSnapbackDelta", "AntiSnapbackTimeout", "OuterBindDead", "OuterBindInvert",
        "DeltaAccelEnabled", "DeltaMultiplier", "DeltaMaxTravel", "DeltaMinTravel", "DeltaEasingDuration", "DeltaMinFactor",
        "FlickRWC", "FlickThreshold", "FlickTime", "MinAngleThreshold",
    ];

    private static readonly string[] LinkedAxial =
        ["DeadZoneX", "DeadZoneY", "MaxZoneX", "MaxZoneY", "AntiDeadZoneX", "AntiDeadZoneY", "MaxOutputX", "MaxOutputY"];

    private void BuildStick(FormTable table, int column, Action<Form> link)
    {
        bool left = column == 0;
        string p = left ? "LS" : "RS"; // приставка свойств модели
        var form = NewForm(table: table, column: column);
        link(form);
        bool Axes() => Get<int>(p + "OutputIndex") == 1;
        bool Flick() => Get<int>(p + "OutputIndex") == 2;
        bool Radial() => Get<int>(p + "DeadTypeIndex") == 0;

        form.Group();
        form.Choice("OutputMode", p + "OutputIndex", Texts("Ui.ModeDisabled", "Controls", "FlickStick"));

        form.Group("DeadZone", Axes);
        form.Choice("DeadZoneType", p + "DeadTypeIndex", Texts("Radial", "Axial"));
        form.Number("DeadZone", p + "DeadZone", 0, 1, 0.01, Radial);
        form.Number("MaxZone", p + "MaxZone", 0, 1, 0.01, Radial);
        Tip(form.Number("AntiDeadZone", p + "AntiDeadZone", 0, 1, 0.01, Radial), "AntiDeadzoneTooltip");
        Tip(form.Number("MaxOutput", p + "MaxOutput", 0, 1, 0.01, Radial), "StickMaxOutputTooltip");
        form.Toggle("Ui.Force", p + "MaxOutputForce", Radial, Loc.Get("StickMaxOutputForceTooltip"));

        var axial = NewForm(() => left ? leftAxial : rightAxial, table, column);
        link(axial);
        axial.Group("DeadZone", () => Axes() && !Radial());
        foreach (string axis in new[] { "X", "Y" })
        {
            string Name(string key) => $"{Loc.Get(key)} {axis}";
            AxialNumber(Name("DeadZone"), "DeadZone" + axis);
            AxialNumber(Name("MaxZone"), "MaxZone" + axis);
            AxialNumber(Name("AntiDeadZone"), "AntiDeadZone" + axis);
            AxialNumber(Name("MaxOutput"), "MaxOutput" + axis);
        }
        void AxialNumber(string text, string property) => axial.Number(text, property, 0, 1, 0.01);

        form.Group("OutputCurve", Axes);
        Curve(form, p, label: "Ui.CurveType");
        form.Number("Sensitivity", p + "Sens", 0.1, 5, 0.1);
        form.Number("VerticalScale", p + "VerticalScale", 0, 4, 0.01);
        form.Toggle("SquareStick", p + "SquareStick");
        form.Number("Ui.SquareRoundness", p + "SquareRoundness", 0, 1000, 1, () => Get<bool>(p + "SquareStick"));
        Tip(form.Number("Ui.Rotation", p + "Rotation", -180, 180), "StickRotationTooltip");
        Tip(form.Number("Fuzz", p + "Fuzz", 0, 100), "StickFuzzTooltip");

        bool Snapback() => Get<bool>(p + "AntiSnapback");
        form.Toggle("AntiSnapback", p + "AntiSnapback");
        form.Number("Ui.Delta", p + "AntiSnapbackDelta", 0, 256, 1, Snapback);
        form.Number("AntiSnapbackTiming", p + "AntiSnapbackTimeout", 0, 1000, 1, Snapback);

        Bind(form, left ? DS4Controls.LSOuter : DS4Controls.RSOuter, Loc.Get("OuterBind"), tip: "StickOuterBindTooltip");
        Tip(form.Number("OuterBtnDead", p + "OuterBindDead", 0, 1, 0.01), "StickOuterBindDeadTooltip");
        form.Toggle("Ui.OuterInvert", p + "OuterBindInvert", null, Loc.Get("StickOuterBindInvertTooltip"));

        form.Group("DeltaAcceleration", Axes);
        bool Delta() => Get<bool>(p + "DeltaAccelEnabled");
        form.Toggle("Ui.Use", p + "DeltaAccelEnabled");
        form.Number("Multiplier", p + "DeltaMultiplier", 0, 10, 0.1, Delta);
        form.Number("MaxTravel", p + "DeltaMaxTravel", 0, 1, 0.01, Delta);
        form.Number("MinTravel", p + "DeltaMinTravel", 0, 1, 0.01, Delta);
        form.Number("EasingDuration", p + "DeltaEasingDuration", 0, 600, 0.1, Delta);
        form.Number("MinFactor", p + "DeltaMinFactor", 1, 10, 0.1, Delta);

        form.Group("FlickStick", Flick);
        form.Number("RealWorldCalibration", p + "FlickRWC", 1, 200, 0.1);
        form.Number("FlickThreshold", p + "FlickThreshold", 0, 1, 0.01);
        form.Number("FlickTime", p + "FlickTime", 0.01, 10, 0.01);
        form.Number("MinAngleThreshold", p + "MinAngleThreshold", 0, 180, 0.5);

        form.Group("StickCalibration");
        string drift = left ? "LeftStickDrift" : "RightStickDrift";
        form.Number("XAxisOffset", drift + "XAxis", -127, 127);
        form.Number("YAxisOffset", drift + "YAxis", -127, 127);
        form.Button("AutomaticallyRecalibrateStick", () => _ = CalibrateStickAsync(left), textKey: "Ui.Find");
    }

    private async Task CalibrateStickAsync(bool left)
    {
        if (Controller is null)
        {
            await Dialogs.MessageAsync(Window.DialogOwner, Loc.Get("Ui.ConnectedOnly"));
            return;
        }
        if (!await Dialogs.ConfirmAsync(Window.DialogOwner, Loc.Get("Ui.StickCalibrationText"), Loc.Get("StickCalibration"), Loc.Get("Save"), Loc.Get("Cancel"))) return;

        var state = Host.Hub.getDS4State(settings.FuncDevNum);
        static sbyte Drift(byte value) => (sbyte)Math.Clamp(value - 128, -127, 127);
        sbyte x = Drift(left ? state.LX : state.RX), y = Drift(left ? state.LY : state.RY);
        if (left) (settings.LeftStickDriftXAxis, settings.LeftStickDriftYAxis) = (x, y);
        else (settings.RightStickDriftXAxis, settings.RightStickDriftYAxis) = (x, y);
        dirty = true;
        RefreshForms();
        await Dialogs.MessageAsync(Window.DialogOwner, Loc.Format("Ui.DriftFound", x, y), Loc.Get("StickCalibration"));
    }

    private FrameworkElement BuildTriggers()
    {
        string[] triggers = ["L2", "R2"];
        var table = new FormTable(NameOf(DS4Controls.L2), NameOf(DS4Controls.R2));
        var link = Link(table, new Pair(() => settings, () => settings, "L2", "R2", LinkedTrigger));
        for (int i = 0; i < triggers.Length; i++)
        {
            string p = triggers[i];
            var form = NewForm(table: table, column: i);
            link(form);
            bool TwoStage() => Get<TwoStageTriggerMode>(p + "TriggerMode") != TwoStageTriggerMode.Disabled;
            bool HipFire() => Get<TwoStageTriggerMode>(p + "TriggerMode") is TwoStageTriggerMode.HipFire or TwoStageTriggerMode.HipFireExclusiveButtons;

            form.Number("DeadZone", p + "DeadZone", 0, 1, 0.01);
            form.Number("MaxZone", p + "MaxZone", 0, 1, 0.01);
            Tip(form.Number("AntiDeadZone", p + "AntiDeadZone", 0, 1, 0.01), "AntiDeadzoneTooltip");
            form.Number("MaxOutput", p + "MaxOutput", 0, 1, 0.01);
            form.Number("Sensitivity", p + "Sens", 0.1, 10, 0.1);
            Curve(form, p);
            form.Choice("TwoStageMode", p + "TriggerMode",
            [
                (Loc.Get("Ui.ModeDisabled"), TwoStageTriggerMode.Disabled),
                (Loc.Get("Ui.PresetNormal"), TwoStageTriggerMode.Normal),
                (Loc.Get("Ui.ModeExclusive"), TwoStageTriggerMode.ExclusiveButtons),
                (Loc.Get("Ui.ModeHairTrigger"), TwoStageTriggerMode.HairTrigger),
                (Loc.Get("Ui.ModeHipFire"), TwoStageTriggerMode.HipFire),
                (Loc.Get("Ui.ModeHipFireExclusive"), TwoStageTriggerMode.HipFireExclusiveButtons),
            ]);
            Bind(form, p == "L2" ? DS4Controls.L2FullPull : DS4Controls.R2FullPull, Loc.Get("FullBtnPull"), TwoStage);
            form.Slider("HipFireDelay", p + "HipFireTime", 0, 5000, 10, HipFire);
        }
        return Scroll(table.Root);
    }

    // Действие «Нажатие до упора» не связываем: у L2 и R2 оно почти всегда разное.
    private static readonly string[] LinkedTrigger =
        ["DeadZone", "MaxZone", "AntiDeadZone", "MaxOutput", "Sens", "OutputCurveIndex", "CustomCurve", "TriggerMode", "HipFireTime"];

    private FrameworkElement BuildSixAxis()
    {
        var table = new FormTable(Loc.Get("Ui.TiltX"), Loc.Get("Ui.TiltZ"));
        for (int i = 0; i < 2; i++)
        {
            string p = i == 0 ? "SX" : "SZ";
            var form = NewForm(table: table, column: i);
            form.Number("DeadZone", p + "DeadZone", 0, 1, 0.01);
            form.Number("MaxZone", p + "MaxZone", 0, 1, 0.01);
            Tip(form.Number("AntiDeadZone", p + "AntiDeadZone", 0, 1, 0.01), "AntiDeadzoneTooltip");
            form.Number("Sensitivity", p + "Sens", 0, 5, 0.1);
            Curve(form, p);
        }
        return Scroll(table.Root);
    }
}
