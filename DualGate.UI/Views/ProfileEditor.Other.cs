using System.Diagnostics;
using DS4Windows;
using DS4Windows.InputDevices;
using DualGate.Controls;
using DualGate.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using RumbleMode = DS4Windows.InputDevices.DualSenseDevice.RumbleEmulationMode;

namespace DualGate.Views;

/// <summary>Виртуальный контроллер, вибрация, мышь от кнопок и прочее.</summary>
public sealed partial class ProfileEditor
{
    private FrameworkElement BuildOther()
    {
        var form = NewCards();
        bool Virtual() => !settings.DInputOnly;

        form.Group();
        form.Note(Loc.Get("Ui.EmulatedNote")).Choice("EmulatedController", [Loc.Get("Ui.NoEmulation"), .. OutContTypeExtensions.All.Select(Names.Of)],
            () => settings.DInputOnly ? 0 : settings.TempControllerIndex + 1,
            value =>
            {
                settings.DInputOnly = value == 0;
                if (value > 0) settings.TempControllerIndex = value - 1;
            });
        var missing = form.Add(Note(Loc.Get("Ui.PadNeedsUsbip")));
        form.OnRefresh(() => missing.Visibility = Virtual() && !Drivers.Usbip && settings.TempConType.NeedsUsbip()
            ? Visibility.Visible : Visibility.Collapsed);
        form.Choice("ProfileEditor.VirtualDS4TrigOutput", nameof(settings.OutputDS4TriggerMode),
        [
            (Loc.Get("DS4OutputTriggersDefault"), DS4TriggerOutputMode.Default),
            (Loc.Get("Analog"), DS4TriggerOutputMode.Analog),
            (Loc.Get("Buttons"), DS4TriggerOutputMode.Buttons),
        ], () => Virtual() && !settings.TempConType.IsXbox());
        var type = settings.TempConType;
        ModelRead += () => type = settings.TempConType;
        form.Changed += () =>
        {
            if (type == settings.TempConType) return;
            type = settings.TempConType;
            mapping.UpdateMappingDevType(type);
        };

        form.Group();
        form.Note(Loc.Get("Ui.DebouncingNote")).Number("Ui.Debouncing", nameof(settings.DebouncingMs), 0, 1000);
        form.Note(Loc.Get("Ui.PollRateNote")).Choice("DS4BTPollRate", nameof(settings.TempBTPollRateIndex), PollRates());
        form.Note(Loc.Get("EnableOutputDataToDS4Tip")).Toggle("EnableOutputDataToDS4", nameof(settings.EnableOutputDataToDS4));
        form.Toggle("IdleDisconnect", nameof(settings.IdleDisconnectExists));
        form.Number("Ui.IdleMinutes", nameof(settings.IdleDisconnect), 1, 60, 1, () => settings.IdleDisconnectExists);

        form.Group();
        form.Number("Ui.RumbleBoost", nameof(settings.RumbleBoost), 0, 200, 5);
        form.Note(Loc.Get("Ui.MotorTestNote")).Row(Loc.Get("Ui.MotorTest"), MotorButtons());
        form.Note(Loc.Get("RumbleMaxSecsTip")).Number("Ui.RumbleStop", nameof(settings.RumbleAutostopTime), 0, 3600);
        form.Toggle("InverseMotors", nameof(settings.InverseRumbleMotors));
        bool DualSense() => Controller is null or DualSenseDevice; // без контроллера профиль может быть и для него
        form.Note(Loc.Get("DualSRumbleModes_Tip")).Choice("Ui.DualSenseRumble", nameof(settings.DualSenseRumbleEmulationPerIndex),
            Texts("DualSRumbleModeAccurate", "DualSRumbleModeLegacy", "DualSRumbleModeDisabled"), DualSense);
        form.Note(Loc.Get("Ui.HapticPowerNote")).Choice("Ui.HapticPower", nameof(settings.DualSenseHapticPowerLevelPerIndex),
            ["100%", "87%", "75%", "62%", "50%", "37%", "25%", "12%"], DualSense);
        form.Note(Loc.Get("DualSRumbleForceGenericRescale_Tip")).Toggle("DualSRumbleForceGenericRescale",
            nameof(settings.EnableGenericRumbleStrRescaleForDualSenseDevices), DualSense);

        form.Group("Ui.ButtonMouse");
        form.Number("MouseSensitivity", nameof(settings.ButtonMouseSensitivity), 0, 255);
        form.Number("Ui.MouseVerticalPercent", nameof(settings.ButtonMouseVerticalScale), 0, 500, 5);
        form.Slider("Ui.MouseOffsetPercent", nameof(settings.ButtonMouseOffset), 0, 100, 0.1);
        var speed = form.Add(Note(""));
        form.OnRefresh(() => speed.Text = Loc.Format("Ui.PixelsPerSecond", settings.OutputMouseSpeed, settings.MouseOffsetSpeed));
        form.Toggle("MouseAcceleration", nameof(settings.MouseAcceleration));

        form.Group("AbsoluteMouseOptions");
        form.Number("Width", nameof(settings.AbsWidth), 0, 1, 0.01);
        form.Number("Height", nameof(settings.AbsHeight), 0, 1, 0.01);
        form.Number("XCenter", nameof(settings.AbsXCenter), 0, 1, 0.01);
        form.Number("YCenter", nameof(settings.AbsYCenter), 0, 1, 0.01);
        form.Number("AntiRadius", nameof(settings.AbsAntiRadius), 0, 1, 0.01);
        form.Toggle("SnapToCenter", nameof(settings.AbsSnapCenter));

        form.Group();
        form.Note(Loc.Get("Ui.LaunchProgramNote")).Row(Loc.Get("Ui.LaunchProgram"), ProgramField(form));
        return Scroll(form.Root);
    }

    // ---- Проверка моторов ----

    private readonly RumblePlayer motors = new();
    private readonly Stopwatch motorTime = new();
    private readonly ToggleButton[] motorButtons = [new(), new()]; // сильный, слабый

    private Grid MotorButtons()
    {
        var field = new Grid { ColumnSpacing = 8 };
        string[] texts = ["Ui.MotorStrong", "Ui.MotorSoft"], names = ["TestHeavy", "TestLight"];
        for (int i = 0; i < 2; i++)
        {
            var button = motorButtons[i];
            button.Content = Loc.Get(texts[i]);
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            AutomationProperties.SetName(button, Loc.Get(names[i]));
            button.Click += (_, _) =>
            {
                motorTime.Restart();
                if (motorButtons.All(b => b.IsChecked != true)) motors.Stop();
                else if (!motors.IsPlaying) motors.Play(_ => MotorPower(), double.PositiveInfinity);
                ShowMotors();
            };
            field.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(button, i);
            field.Children.Add(button);
        }
        ShowMotors();
        return field;
    }

    /// <summary>С силой и порядком моторов из профиля: их правку чувствуешь сразу.</summary>
    private (double Heavy, double Light) MotorPower()
    {
        double power = Controller is DualSenseDevice && !settings.EnableGenericRumbleStrRescaleForDualSenseDevices ? 1 : settings.RumbleBoost / 100.0;
        double heavy = motorButtons[0].IsChecked == true ? power : 0, light = motorButtons[1].IsChecked == true ? power : 0;
        return settings.InverseRumbleMotors ? (light, heavy) : (heavy, light);
    }

    private void ShowMotors()
    {
        if (settings is null) return;
        var pad = Controller;
        foreach (var button in motorButtons) button.IsEnabled = pad is not null;
        if (!motors.IsPlaying) return;
        int limit = settings.RumbleAutostopTime;
        if (pad is null || (limit > 0 && motorTime.Elapsed.TotalSeconds >= limit))
        {
            StopMotors();
            return;
        }
        if (pad is DualSenseDevice dualSense)
        {
            var mode = (DualSenseDevice.RumbleEmulationMode)settings.DualSenseRumbleEmulationPerIndex;
            dualSense.UseRumble = mode != DualSenseDevice.RumbleEmulationMode.Disabled;
            dualSense.UseAccurateRumble = mode == DualSenseDevice.RumbleEmulationMode.Accurate;
            dualSense.HapticPowerLevel = (byte)settings.DualSenseHapticPowerLevelPerIndex;
        }
        motors.Show(pad);
    }

    private void StopMotors()
    {
        foreach (var button in motorButtons) button.IsChecked = false;
        motors.Stop();
    }

    /// <summary>Поле с именем программы: нажатие выбирает, крестик убирает.</summary>
    private Grid ProgramField(Form form)
    {
        var name = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
        var choose = new Button { Content = name, HorizontalAlignment = HorizontalAlignment.Stretch };
        choose.Click += (_, _) => _ = ChooseProgramAsync(form);
        var clear = new Button { Margin = new Thickness(4, 0, 0, 0), Style = (Style)Application.Current.Resources["IconButtonStyle"], Content = new FontIcon { Glyph = "\uE711", FontSize = 12 } };
        AutomationProperties.SetName(clear, Loc.Get("Ui.ClearProgram"));
        ToolTipService.SetToolTip(clear, Loc.Get("Ui.ClearProgram"));
        clear.Click += (_, _) =>
        {
            settings.ResetLauchProgram();
            dirty = true;
            form.Refresh();
        };
        form.OnRefresh(() =>
        {
            name.Text = settings.LaunchProgramExists ? Path.GetFileName(settings.LaunchProgram) : Loc.Get("Browse");
            AutomationProperties.SetName(choose, $"{Loc.Get("Ui.LaunchProgram")}: {name.Text}");
            ToolTipService.SetToolTip(choose, settings.LaunchProgramExists ? settings.LaunchProgram : null);
            clear.Visibility = settings.LaunchProgramExists ? Visibility.Visible : Visibility.Collapsed;
        });
        var field = new Grid { Children = { choose, clear } };
        field.ColumnDefinitions.Add(new ColumnDefinition());
        field.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(clear, 1);
        return field;
    }

    private static IEnumerable<string> PollRates()
    {
        string unit = Loc.Get("Ui.MsShort"), hertz = Loc.Get("Ui.HzShort");
        yield return $"{Loc.Get("Ui.PollMax")} (1 {unit})";
        int[] rates = [1000, 500, 333, 250, 200, 166, 142, 125, 111, 100, 90, 83, 76, 71, 66, 62];
        for (int i = 0; i < rates.Length; i++) yield return $"{rates[i]} {hertz} ({i + 1} {unit})";
    }

    private async Task ChooseProgramAsync(Form form)
    {
        string path = await Dialogs.OpenFileAsync(Window.DialogOwner, ".exe");
        if (path is null) return;
        settings.UpdateLaunchProgram(path);
        dirty = true;
        form.Refresh();
    }
}
