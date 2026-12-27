using System.ComponentModel;
using System.Diagnostics;

namespace DualGate.Services;

public static class Shell
{
    /// <summary>Открывает папку, файл или ссылку средствами Windows. Ошибка пишется в журнал.</summary>
    public static Process Open(string target, string arguments = "")
    {
        try
        {
            return Process.Start(new ProcessStartInfo(target, arguments)
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex) when (ex is Win32Exception or FileNotFoundException)
        {
            Log.Add($"{target}: {ex.Message}", warning: true);
            return null;
        }
    }
}