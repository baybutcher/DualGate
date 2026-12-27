using DualGate.Services;
using DS4Windows;
using DS4Windows.InputDevices;

namespace DualGate.Controls;

/// <summary>Какой геймпад нарисован в тесте.</summary>
public enum PadModel { DualShock4, DualSense, DualSenseEdge, Xbox, Switch, Universal }

internal static class PadModels
{
    private const int DualSenseEdgeProduct = 0x0DF2;

    public static bool IsPlayStation(this PadModel model) => model <= PadModel.DualSenseEdge;

    /// <summary>Рисунок, который подходит контроллеру.</summary>
    public static PadModel For(DS4Device device) => device.DeviceType switch
    {
        InputDeviceType.SwitchPro or InputDeviceType.JoyConL or InputDeviceType.JoyConR or InputDeviceType.JoyConGrip => PadModel.Switch,
        InputDeviceType.DualSense => device.HidDevice.Attributes.ProductId == DualSenseEdgeProduct ? PadModel.DualSenseEdge : PadModel.DualSense,
        InputDeviceType.Xbox => PadModel.Xbox,
        _ => PadModel.DualShock4,
    };

    /// <summary>Название кнопки, как она подписана на этом геймпаде.</summary>
    public static string NameOf(this PadModel model, DS4Controls control) => (model switch
    {
        _ when model.IsPlayStation() => null,
        PadModel.Switch => control switch
        {
            DS4Controls.Cross => "B", DS4Controls.Circle => "A", DS4Controls.Square => "Y", DS4Controls.Triangle => "X",
            DS4Controls.L1 => "L", DS4Controls.R1 => "R", DS4Controls.L2 => "ZL", DS4Controls.R2 => "ZR",
            DS4Controls.Share => "−", DS4Controls.Options => "+", DS4Controls.PS => "Home",
            _ => null,
        },
        _ => control switch
        {
            DS4Controls.Cross => "A", DS4Controls.Circle => "B", DS4Controls.Square => "X", DS4Controls.Triangle => "Y",
            DS4Controls.L1 => "LB", DS4Controls.R1 => "RB", DS4Controls.L2 => "LT", DS4Controls.R2 => "RT",
            DS4Controls.L3 => "LS", DS4Controls.R3 => "RS",
            DS4Controls.Share => "View", DS4Controls.Options => "Menu", DS4Controls.PS => model == PadModel.Xbox ? "Xbox" : "Home",
            DS4Controls.Capture when model == PadModel.Xbox => "Share",
            DS4Controls.L2FullPull => Loc.Format("Ui.FullPull", "LT"), DS4Controls.R2FullPull => Loc.Format("Ui.FullPull", "RT"),
            _ => null,
        },
    }) ?? Names.Of(control);
}
