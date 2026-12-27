using DS4Windows;
using DualGate.Controls;
using DualGate.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.System;

namespace DualGate.Views;

/// <summary>Тест кнопок и стиков: рисунок, список нажатого, круги стиков и вибрация.</summary>
public sealed partial class ButtonsTest : UserControl, ITestTab
{
    private static readonly (DS4Controls Control, Func<DS4State, bool> Pressed)[] Buttons =
    [
        (DS4Controls.Cross, s => s.Cross), (DS4Controls.Circle, s => s.Circle), (DS4Controls.Square, s => s.Square), (DS4Controls.Triangle, s => s.Triangle),
        (DS4Controls.DpadUp, s => s.DpadUp), (DS4Controls.DpadDown, s => s.DpadDown), (DS4Controls.DpadLeft, s => s.DpadLeft), (DS4Controls.DpadRight, s => s.DpadRight),
        (DS4Controls.L1, s => s.L1), (DS4Controls.R1, s => s.R1), (DS4Controls.L2, s => s.L2 > 0), (DS4Controls.R2, s => s.R2 > 0),
        (DS4Controls.L3, s => s.L3), (DS4Controls.R3, s => s.R3), (DS4Controls.Share, s => s.Share), (DS4Controls.Options, s => s.Options),
        (DS4Controls.PS, s => s.PS), (DS4Controls.Mute, s => s.Mute), (DS4Controls.Capture, s => s.Capture),
        (DS4Controls.SideL, s => s.SideL), (DS4Controls.SideR, s => s.SideR), (DS4Controls.FnL, s => s.FnL), (DS4Controls.FnR, s => s.FnR),
        (DS4Controls.BLP, s => s.BLP), (DS4Controls.BRP, s => s.BRP),
    ];

    private readonly GamepadPicture picture = new() { MaxHeight = 520 };
    private readonly PressedBar bar = new();
    /// <summary>Какой геймпад рисовать. Сначала — по самому контроллеру.</summary>
    private readonly ComboBox model = new() { Width = 170, ItemsSource = new[] { "DualShock 4", "DualSense", "DualSense Edge", "Xbox", "Switch", Loc.Get("Ui.PadUniversal") } };
    private DS4Device device;

    public FrameworkElement Action => model;

    private readonly RumblePlayer player = new();

    public ButtonsTest()
    {
        bar.Impulse += (heavy, light, seconds) => player.Play(_ => (heavy, light), seconds);
        AutomationProperties.SetName(model, Loc.Get("Ui.PadPicture"));
        ToolTipService.SetToolTip(model, Loc.Get("Ui.PadPicture"));
        model.SelectionChanged += (_, _) => { if (model.SelectedIndex >= 0) picture.Model = (PadModel)model.SelectedIndex; };
        // Кнопки проверяемого геймпада не должны открывать и листать список.
        model.PreviewKeyDown += (_, e) => e.Handled |= e.Key is >= VirtualKey.GamepadA and <= VirtualKey.GamepadRightThumbstickLeft;
        Grid.SetRow(picture, 1);
        Content = new Grid
        {
            RowSpacing = 16,
            Margin = new Thickness(20, 0, 20, 20),
            RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition() },
            Children = { bar, picture },
        };
    }

    public void Show(TestFrame frame)
    {
        if (device != frame.Device) model.SelectedIndex = (int)PadModels.For(device = frame.Device);
        player.Show(frame.Device);
        picture.Show(frame);
        var names = Buttons.Where(b => b.Pressed(frame.Raw)).Select(b => picture.Model.NameOf(b.Control)).ToList();
        if (frame.Raw.TouchButton) names.Add(Loc.Get("Ui.TouchpadClick"));
        bar.Text = names.Count == 0 ? Loc.Get("Ui.NothingPressed") : Loc.Format("Ui.Pressed", string.Join(", ", names));
    }

    public void Stop()
    {
        player.Stop();
        picture.Reset();
    }
}
