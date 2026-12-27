using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using WinRT.Interop;

namespace DualGate.Services;

/// <summary>
/// WinUI отдаёт кадр нового размера позже, чем Windows сдвигает рамку, и у правого и нижнего края мелькала чёрная полоса.
/// Под содержимым лежит такой же фон, но от самой Windows: он растёт вместе с рамкой и закрывает этот промежуток.
/// До Windows 11 22H2 такого фона нет, там всё остаётся как было.
/// </summary>
public static class WindowEdge
{
    private const int UseImmersiveDarkMode = 20, SystemBackdropType = 38, Mica = 2;

    public static void Fill(Window window, bool dark)
    {
        var handle = WindowNative.GetWindowHandle(window);
        int theme = dark ? 1 : 0, type = Mica;
        _ = DwmSetWindowAttribute(handle, UseImmersiveDarkMode, ref theme, sizeof(int));
        if (DwmSetWindowAttribute(handle, SystemBackdropType, ref type, sizeof(int)) < 0) return;
        var all = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        _ = DwmExtendFrameIntoClientArea(handle, ref all);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins
    {
        public int Left, Right, Top, Bottom;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr window, ref Margins margins);
}
