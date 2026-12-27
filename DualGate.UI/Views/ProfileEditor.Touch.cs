using DS4Windows;
using DualGate.Controls;
using DualGate.Services;
using Microsoft.UI.Xaml;
using TouchButtonMode = DS4Windows.Mouse.TouchButtonActivationMode;

namespace DualGate.Views;

/// <summary>Тачпад и подсветка.</summary>
public sealed partial class ProfileEditor
{
    private FrameworkElement BuildTouchpad()
    {
        var form = NewCards();
        Func<bool> Mode(int index) => () => settings.TouchpadOutputIndex == index;
        bool Used() => settings.TouchpadOutputIndex != 4;

        form.Group();
        form.Choice("OutputMode", nameof(settings.TouchpadOutputIndex), Texts("Mouse", "Controls", "MouseJoystick", "AbsoluteMouse", "Passthru"));
        form.Add(Note(Loc.Get("ViGEm117MinNeeded")), () => !Used() && !settings.UsingMinViGEm173333);
        form.Choice("Ui.TouchButtonMode", Texts("Ui.Click", "Ui.Touch", "Ui.Release"),
            () => (int)Global.TouchpadButtonMode[device], value => Global.TouchpadButtonMode[device] = (TouchButtonMode)value, Used);
        form.Note(Loc.Get("Ui.PassClickNote")).Toggle("Ui.PassClick", nameof(settings.TouchpadClickPassthru), Used);
        form.Note(Loc.Get("Resources:EnableTouchToggle")).Toggle("EnableTouchpadToggle", nameof(settings.EnableTouchpadToggle));
        form.Note(Loc.Get("Resources:TouchpadOffTip")).Toggle("Ui.StartOff", nameof(settings.StartTouchpadOff), Mode(0));

        // Мышь: движение
        bool Moves() => settings.TouchSenExists;
        form.Group(null, Mode(0));
        form.Toggle("TouchSlide", nameof(settings.TouchSenExists));
        form.Number("Sensitivity", nameof(settings.TouchSens), 1, 255, 1, Moves); // хранится в байте: в оригинале поле шло до 500 и после 255 начинало с нуля
        form.Note(Loc.Get("TouchpadJitterCompTooltip")).Toggle("Ui.Jitter", nameof(settings.TouchJitter), Moves);
        form.Note(Loc.Get("TouchpadMinThresholdTooltip")).Number("Ui.MinThreshold", nameof(settings.TouchRelMouseMinThreshold), 1, 40, 0.1, Moves);
        form.Note(Loc.Get("TouchpadRotationTooltip")).Number("Ui.Rotation", nameof(settings.TouchRelMouseRotation), -180, 180, 1, Moves);
        form.Choice("Ui.Invert", nameof(settings.TouchInvertIndex), InvertNames(), Moves);
        form.CheckList("Ui.DisableInvert", TriggerItems(),
            () => (Global.TouchDisInvertTriggers[device] ?? []).ToHashSet(),
            (set, _) =>
            {
                set.Remove(AlwaysOn);
                Global.TouchDisInvertTriggers[device] = set.Count == 0 ? [AlwaysOn] : [.. set.Order()];
            }, () => Moves() && settings.TouchInvertIndex != 0);
        form.Note(Loc.Get("TouchpadTrackballEnableTooltip")).Toggle("Ui.Trackball", nameof(settings.TouchTrackball), Moves);
        form.Note(Loc.Get("TouchpadTrackballFrictionTooltip")).Number("Ui.Friction", nameof(settings.TouchTrackballFriction), 0.1, 20, 0.1,
            () => Moves() && settings.TouchTrackball);
        double friction = settings.TouchTrackballFriction;
        ModelRead += () => friction = settings.TouchTrackballFriction;
        form.Changed += () =>
        {
            if (friction == settings.TouchTrackballFriction) return;
            friction = settings.TouchTrackballFriction;
            if (HasSlot) Host.Hub.touchPad[device]?.ResetTrackAccel(friction);
        };

        // Мышь: касания и прокрутка
        form.Group(null, Mode(0));
        form.Note(Loc.Get("Ui.TouchTapNote")).Toggle("TouchTap", nameof(settings.TouchTapExists));
        form.Number("Ui.TouchTapValue", nameof(settings.TouchTap), 1, 255, 1, () => settings.TouchTapExists);
        form.Note(Loc.Get("Resources:TapAndHold")).Toggle("Ui.DoubleTap", nameof(settings.TouchDoubleTap), () => settings.TouchTapExists);
        form.Note(Loc.Get("Resources:BestUsedRightSide")).Toggle("Ui.LowerRight", nameof(settings.LowerRightTouchRMB));
        form.Toggle("TouchScroll", nameof(settings.TouchScrollExists));
        form.Number("Ui.TouchScrollValue", nameof(settings.TouchScroll), 1, 500, 1, () => settings.TouchScrollExists);

        // Кнопки
        form.Group(null, Mode(1));
        foreach (var control in new[] { DS4Controls.SwipeUp, DS4Controls.SwipeDown, DS4Controls.SwipeLeft, DS4Controls.SwipeRight }) Bind(form, control);

        // Стик, как мышь
        const string p = "TouchMouseStick";
        form.Group(null, Mode(2));
        StickOutput(form, p, () =>
        {
            Invert(form, p);
            form.Note(Loc.Get("TouchpadRotationTooltip")).Number("Ui.Rotation", p + "Rotation", -180, 180);
            form.Choice("OutputCurve", p + "OutputCurve",
                settings.TouchMouseStickOutputCurveOptions.Select(o => (Loc.Get(o.ChoiceValue.ToString()), o.ChoiceValue)));
        });
        form.Group(null, Mode(2));
        form.Note(Loc.Get("Ui.StickTrackballNote")).Toggle("Ui.Trackball", p + "Trackball");
        form.Note(Loc.Get("TouchpadTrackballFrictionTooltip")).Number("Ui.Friction", p + "TrackballFriction", 0.1, 20, 0.1, () => settings.TouchMouseStickTrackball);
        form.Toggle("Ui.Smoothing", p + "Smooth");
        OneEuro(form, p + "OneEuroMinCutoff", p + "OneEuroBeta", () => settings.TouchMouseStickSmooth);

        // Абсолютная мышь
        form.Group(null, Mode(3));
        form.Note(Loc.Get("Ui.AbsZoneNote")).Number("Ui.MaxZoneX", nameof(settings.TouchAbsMouseMaxZoneX), 0, 100);
        form.Number("Ui.MaxZoneY", nameof(settings.TouchAbsMouseMaxZoneY), 0, 100);
        form.Toggle("Ui.SnapCenter", nameof(settings.TouchAbsMouseSnapCenter));
        return Scroll(form.Root);
    }

    private FrameworkElement BuildLightbar()
    {
        // Цвета раскрываются карточками, как в особых действиях, поэтому и остальное — отдельными карточками.
        var form = new Form(() => settings) { Cards = true, EqualFields = true };
        form.Changed += () => dirty = true;
        forms.Add(form);
        bool Normal() => settings.LightbarModeIndex == 0;

        void Color(string key, Func<Windows.UI.Color> read, Action<Windows.UI.Color> write, Func<bool> visible = null) =>
            form.Icon("\uE790").Color(key, read,
                color =>
                {
                    write(color);
                    Lightbar.Preview(device, color);
                }, visible,
                () => Lightbar.Preview(device, read()),
                () => Lightbar.EndPreview(device));

        form.Icon("\uEA80").Choice("OutputMode", nameof(settings.LightbarModeIndex), Texts("Normal", "Passthru"));
        form.Add(Note(Loc.Get("DS4LightbarPassthruDisabled")), () => !Normal() && !settings.UsingMinViGEm173333);
        Color("Ui.LightbarColor", () => settings.MainColor, c => settings.UpdateMainColor(c), Normal);
        bool Rainbow() => Normal() && settings.RainbowExists;
        form.Icon("\uE771").Note(Loc.Get("Ui.RainbowNote")).Toggle("Ui.Rainbow", nameof(settings.RainbowExists), Normal);
        form.Icon("\uE823").Number("Ui.RainbowSeconds", nameof(settings.Rainbow), 1, 60, 1, Rainbow);
        form.Icon("\uE7A1").Number("Ui.RainbowMax", nameof(settings.MaxSatRainbow), 0, 100, 1, Rainbow);

        // Небольшой отступ отделяет заряд, зарядку и низкий заряд.
        form.Icon("Battery60").Note(Loc.Get("Ui.ColorByBatteryNote")).Toggle("Ui.ColorByBattery", nameof(settings.ColorBatteryPercent), Normal).Margin = new Thickness(0, 8, 0, 0);
        // При радуге ядро эти цвета не берёт.
        bool ByBattery() => Normal() && settings.ColorBatteryPercent && !settings.RainbowExists;
        Color("Ui.ColorEmpty", () => settings.LowColorMedia, c => settings.UpdateLowColor(c), ByBattery);
        Color("Ui.ColorFull", () => settings.FullColorMedia, c => settings.UpdateFullColor(c), ByBattery);

        form.Icon("\uE945").Choice("Ui.WhileCharging", nameof(settings.ChargingType), Texts("Ui.Unchanged", "Ui.Pulse", "Ui.Rainbow", "Color"), Normal).Margin = new Thickness(0, 8, 0, 0);
        Color("Ui.ChargingColor", () => settings.ChargingColorMedia, c => settings.UpdateChargingColor(c), () => Normal() && settings.ChargingType == 3);

        form.Icon("Battery10").Choice("Ui.FlashType", nameof(settings.FlashTypeIndex), Texts("Ui.Flash", "Ui.Pulse"), Normal).Margin = new Thickness(0, 8, 0, 0);
        form.Icon("Battery50").Number("Ui.FlashAt", nameof(settings.FlashAt), 0, 100, 10, Normal);
        Color("Ui.FlashColor", () => settings.FlashColorMedia, c => settings.UpdateFlashColor(c), Normal);
        return Scroll(form.Root);
    }
}
