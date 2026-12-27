using DS4Windows;
using DualGate.Controls;
using DualGate.Services;
using DS4WinWPF.DS4Forms.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using LEDBarMode = DS4Windows.DualSenseControllerOptions.LEDBarMode;
using MuteLEDMode = DS4Windows.DualSenseControllerOptions.MuteLEDMode;

namespace DualGate.Views;

/// <summary>Параметры подключённых контроллеров: светодиоды DualSense, режим JoyCon и другие особенности моделей.</summary>
public sealed partial class DeviceOptionsView : EditorView
{
    private readonly ControllerRegDeviceOptsViewModel model = new(Global.DeviceOptions, Host.Hub);

    public DeviceOptionsView()
    {
        var root = new StackPanel { Spacing = 4 };
        AddJoyConPair(root);
        for (int i = 0; i < model.CurrentInputDevices.Count; i++) AddDevice(root, i);
        if (model.CurrentInputDevices.Count == 0)
            root.Children.Add(new TextBlock { Text = Loc.Get("Ui.ConnectForOptions"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 16, 0, 0) });
        Content = Layout(Header(Title(Loc.Get("Ui.PerControllerOptions")), Button("Ui.Done", () => Close(true), accent: true)), Scroll(root));
    }

    private static void AddJoyConPair(StackPanel root)
    {
        root.Children.Add(Section("JoyCon"));
        var form = new Form(Global.DeviceOptions.JoyConDeviceOpts);
        form.Group();
        form.Choice("ControllerRegOptWin.LinkMode", nameof(JoyConDeviceOptions.LinkedMode),
        [
            (Loc.Get("Ui.JoyConSplit"), JoyConDeviceOptions.LinkMode.Split),
            (Loc.Get("Ui.JoyConJoined"), JoyConDeviceOptions.LinkMode.Joined),
        ]);
        form.Choice("ControllerRegOptWin.JoinedGyroProvider", nameof(JoyConDeviceOptions.JoinGyroProv),
        [
            (Loc.Get("Ui.Left"), JoyConDeviceOptions.JoinedGyroProvider.JoyConL),
            (Loc.Get("Ui.Right"), JoyConDeviceOptions.JoinedGyroProvider.JoyConR),
        ]);
        AddReconnectNote(form);
        root.Children.Add(form.Root);
    }

    private void AddDevice(StackPanel root, int index)
    {
        model.ControllerSelectedIndex = index;
        model.FindFittingDataContext();
        Form form;
        switch (model.CurrentInputDevices[index].Device.optionsStore)
        {
            case DS4ControllerOptions ds4:
                form = new Form(ds4);
                form.Group();
                form.Toggle("Copycat", nameof(ds4.IsCopyCat), tip: Loc.Get("CopycatTip"));
                break;

            case DualSenseControllerOptions dualSense:
                form = new Form(dualSense);
                form.Group();
                form.Choice("ControllerRegOptWin.PlayerLEDMode", nameof(dualSense.LedMode),
                [
                    (Loc.Get("Ui.Off"), LEDBarMode.Off),
                    (Loc.Get("Ui.LedMultiple"), LEDBarMode.MultipleControllers),
                    (Loc.Get("Ui.LedBattery"), LEDBarMode.BatteryPercentage),
                    (Loc.Get("Ui.On"), LEDBarMode.On),
                ]);
                form.Choice("ControllerRegOptWin.MuteLEDMode", nameof(dualSense.MuteLedMode),
                [
                    (Loc.Get("Ui.Off"), MuteLEDMode.Off),
                    (Loc.Get("Ui.On"), MuteLEDMode.On),
                    (Loc.Get("Ui.LedPulse"), MuteLEDMode.Pulse),
                ]);
                break;

            case SwitchProControllerOptions switchPro:
                form = new Form(switchPro);
                form.Group();
                form.Toggle("ControllerRegOptWin.EnableHomeLED", nameof(switchPro.EnableHomeLED));
                AddReconnectNote(form);
                break;

            case JoyConControllerOptions joyCon:
                form = new Form(joyCon);
                form.Group();
                form.Toggle("ControllerRegOptWin.EnableHomeLED", nameof(joyCon.EnableHomeLED));
                AddReconnectNote(form);
                break;

            default:
                return; // у этой модели своих параметров нет
        }
        root.Children.Add(Section(model.CurrentInputDevices[index].IdText));
        root.Children.Add(form.Root);
    }

    private static void AddReconnectNote(Form form) => form.Add(new TextBlock
    {
        Text = Loc.Get("ChangeOnNewDeviceConn"),
        TextWrapping = TextWrapping.Wrap,
        Style = (Style)Application.Current.Resources["SecondaryTextStyle"],
    });

    private static TextBlock Section(string text) => new()
    {
        Text = text,
        Style = (Style)Application.Current.Resources["SectionStyle"],
    };

    protected override void OnClosing(bool save)
    {
        model.SaveControllerConfigs();
        AppSettings.Current.SaveSoon();
    }
}
