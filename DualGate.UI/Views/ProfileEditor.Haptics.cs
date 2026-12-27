using DS4Windows;
using DS4Windows.InputDevices;
using DualGate.Controls;
using DualGate.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DualGate.Views;

/// <summary>Адаптивные курки и подробная вибрация.</summary>
public sealed partial class ProfileEditor
{
    private HapticsSettings Haptics => Global.HapticsSettings[device];

    private FrameworkElement BuildAdaptiveTriggers()
    {
        var form = NewForm(() => Haptics);

        var hint = form.Add(new InfoBar { IsClosable = false, Margin = new Thickness(0, 0, 0, 8) });
        form.OnRefresh(() =>
        {
            bool input = Controller is DualSenseDevice;
            bool output = !settings.DInputOnly && settings.TempConType is OutContType.DualSense or OutContType.DualSenseEdge;
            hint.IsOpen = !input || !output;
            hint.Message = Loc.Get(input ? "Ui.HxNeedsVirtual" : "Ui.HxOnlyDualSense");
        });

        form.Group();
        form.Note(Loc.Get("Ui.HxGameTriggersTip")).Toggle("Ui.HxGameTriggers", nameof(Haptics.GameTriggers));
        form.Choice("Ui.HxPriority", nameof(Haptics.Priority),
            [(Loc.Get("Ui.HxGameFirst"), TriggerPriority.Game), (Loc.Get("Ui.HxProfileFirst"), TriggerPriority.Profile)],
            () => Haptics.GameTriggers);
        var shake = form.Choice("Ui.HxShake", nameof(Haptics.TriggerShake),
        [
            (Loc.Get("Ui.ModeDisabled"), TriggerShake.Off),
            (Loc.Get("Ui.HxBothTriggers"), TriggerShake.Both),
            (Loc.Get("Ui.HxRightOnly"), TriggerShake.RightOnly),
            (Loc.Get("Ui.HxLeftOnly"), TriggerShake.LeftOnly),
        ]);
        ToolTipService.SetToolTip(shake, Loc.Get("Ui.HxShakeTip"));

        var table = new FormTable("L2", "R2");
        var link = Link(table, new Pair(() => Haptics.LeftTrigger, () => Haptics.RightTrigger, "", "",
            [nameof(ProfileTrigger.Effect), nameof(ProfileTrigger.Start), nameof(ProfileTrigger.End), nameof(ProfileTrigger.Strength),
            nameof(ProfileTrigger.EndStrength), nameof(ProfileTrigger.Frequency), nameof(ProfileTrigger.Captured)]));
        var curves = new TriggerCurve[2];
        for (int side = 0; side < 2; side++) curves[side] = BuildTrigger(table, side, link);
        table.Root.Margin = new Thickness(0, 8, 0, 0);
        form.Root.Children.Add(table.Root);

        var view = Scroll(form.Root);
        table.PutBottom(new TriggerTest(this, view, curves).Button);
        return view;
    }

    private FrameworkElement BuildHaptics()
    {
        var form = NewForm(() => Haptics);
        form.EqualFields = true;
        form.Group();
        HapticsRows.Add(form, () => Haptics, () => Controller is DualSenseDevice);
        return Scroll(form.Root);
    }

    private TriggerCurve BuildTrigger(FormTable table, int side, Action<Form> link)
    {
        ProfileTrigger Trigger() => side == 0 ? Haptics.LeftTrigger : Haptics.RightTrigger;
        var form = NewForm(Trigger, table, side);
        link(form);
        Func<bool> When(params ProfileTriggerMode[] modes) => () => modes.Contains(Trigger().Effect);
        form.Choice("Ui.HxEffect", nameof(ProfileTrigger.Effect),
        [
            (Loc.Get("Ui.HxNoEffect"), ProfileTriggerMode.Off),
            (Loc.Get("Ui.HxResistance"), ProfileTriggerMode.Resistance),
            (Loc.Get("Ui.HxSlope"), ProfileTriggerMode.Slope),
            (Loc.Get("Ui.HxWeapon"), ProfileTriggerMode.Weapon),
            (Loc.Get("Ui.HxBow"), ProfileTriggerMode.Bow),
            (Loc.Get("Rumble"), ProfileTriggerMode.Vibration),
            (Loc.Get("Ui.HxCaptured"), ProfileTriggerMode.Captured),
        ]);
        form.Choice("Ui.HxPreset", nameof(ProfileTrigger.Preset), [Loc.Get("Ui.HxPresetNone"), .. ProfileTrigger.Presets.Select(p => Loc.Get("Ui.HxPreset" + p.Id))]);
        // Строка у обеих сторон одна, даже если эффекты разные: в подписи общий предел, в поле — свой.
        void Zone(string key, string property, Func<ProfileTrigger, (int Min, int Max)> range, params ProfileTriggerMode[] modes)
        {
            var row = (Grid)form.Number(key, property, 0, 9, 1, When(modes), () => range(Trigger()));
            form.OnRefresh(() =>
            {
                var ranges = new[] { Haptics.LeftTrigger, Haptics.RightTrigger }.Where(t => modes.Contains(t.Effect)).Select(range).ToList();
                if (ranges.Count > 0) ((TextBlock)row.Children[0]).Text = $"{Loc.Get(key)} ({ranges.Min(r => r.Min)}–{ranges.Max(r => r.Max)})";
            });
        }
        Zone("Ui.HxStart", nameof(ProfileTrigger.Start), t => t.StartRange,
            ProfileTriggerMode.Resistance, ProfileTriggerMode.Slope, ProfileTriggerMode.Weapon, ProfileTriggerMode.Bow, ProfileTriggerMode.Vibration);
        Zone("Ui.HxEnd", nameof(ProfileTrigger.End), t => t.EndRange, ProfileTriggerMode.Slope, ProfileTriggerMode.Weapon, ProfileTriggerMode.Bow);
        form.Number("Ui.HxStrength8", nameof(ProfileTrigger.Strength), 1, 8, 1,
            When(ProfileTriggerMode.Resistance, ProfileTriggerMode.Slope, ProfileTriggerMode.Weapon, ProfileTriggerMode.Bow, ProfileTriggerMode.Vibration));
        form.Number("Ui.HxEndStrength", nameof(ProfileTrigger.EndStrength), 1, 8, 1, When(ProfileTriggerMode.Slope));
        form.Number("Ui.HxSnap", nameof(ProfileTrigger.EndStrength), 1, 8, 1, When(ProfileTriggerMode.Bow));
        form.Number("Ui.HxFrequency", nameof(ProfileTrigger.Frequency), 1, 255, 1, When(ProfileTriggerMode.Vibration));
        ToolTipService.SetToolTip(form.Button("Ui.HxCapture", () => _ = CaptureAsync(Trigger(), side), When(ProfileTriggerMode.Captured), "Ui.HxTake"),
            Loc.Get("Ui.HxCaptureTip"));
        return AddCurve(form, () => Trigger().Effect == ProfileTriggerMode.Off ? null : Trigger().Encode(), () => Trigger().Effect != ProfileTriggerMode.Off);
    }

    private static TriggerCurve AddCurve(Form form, Func<byte[]> encode, Func<bool> visible)
    {
        var curve = new TriggerCurve(live: false);
        form.OnRefresh(() => curve.Show(encode())); // раньше строки: имя для чтеца кривая ставит себе сама
        form.Row(Loc.Get("Ui.HxCurve"), curve, visible);
        return curve;
    }

    private async Task CaptureAsync(ProfileTrigger trigger, int side)
    {
        int slot = settings.FuncDevNum;
        byte[] block = slot < Host.Hub.Haptics.Length ? Host.Hub.Haptics[slot]?.LastGameEffect(side) : null;
        if (block is null)
        {
            await Dialogs.MessageAsync(Window.DialogOwner, Loc.Get("Ui.HxNothingCaptured"));
            return;
        }
        trigger.Captured = block;
        dirty = true;
        RefreshForms();
    }
}
