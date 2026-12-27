using DS4Windows;
using Windows.UI;

namespace DualGate.Services;

/// <summary>Перевод цветов контроллера и временная подсветка контроллера при выборе цвета.</summary>
public static class Lightbar
{
    public static Color ToUi(this DS4Color color) => Color.FromArgb(255, color.red, color.green, color.blue);
    public static DS4Color ToDs4(this Color color) => new(color.R, color.G, color.B);

    /// <summary>Показывает цвет на подсветке контроллера, пока открыта палитра.</summary>
    public static void Preview(int device, Color color)
    {
        if (device >= ControlService.CURRENT_DS4_CONTROLLER_LIMIT) return;
        DS4LightBar.forcedColor[device] = color.ToDs4();
        DS4LightBar.forcedFlash[device] = 0;
        DS4LightBar.forcelight[device] = true;
    }

    public static void EndPreview(int device)
    {
        if (device >= ControlService.CURRENT_DS4_CONTROLLER_LIMIT) return;
        DS4LightBar.forcedColor[device] = new DS4Color(0, 0, 0);
        DS4LightBar.forcedFlash[device] = 0;
        DS4LightBar.forcelight[device] = false;
    }
}
