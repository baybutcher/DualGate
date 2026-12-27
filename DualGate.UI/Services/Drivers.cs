using System.Text.RegularExpressions;
using DS4Windows;
using Microsoft.Win32;

namespace DualGate.Services;

public enum DriverChoice { Auto, ViGEmBus, Usbip }

/// <summary>Какие драйверы виртуальных контроллеров есть в системе и чем их удалить.</summary>
public static partial class Drivers
{
    private const string UsbipDevice = @"ROOT\USBIP_WIN2\UDE";

    public static bool Usbip { get; private set; }

    /// <summary>Программой можно пользоваться: есть хотя бы один драйвер.</summary>
    public static bool Ready => Usbip || Vigem;

    public static bool Vigem => Global.IsRunningSupportedViGEmBus();

    /// <summary>
    /// Xbox 360 и DS4 создаёт usbip, а ViGEmBus — если usbip нет или пользователь выбрал его сам.
    /// Выбранный, но удалённый драйвер заменяет второй.
    /// </summary>
    public static bool UseUsbip => Usbip && (!Vigem || UiState.Current.VirtualDriver != DriverChoice.ViGEmBus);

    public static void Refresh()
    {
        Global.RefreshViGEmBusInfo();
        Usbip = FindUsbip();
    }

    /// <summary>Ищем само устройство: служба и файлы драйвера остаются в реестре и после удаления.</summary>
    private static bool FindUsbip()
    {
        using var root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\ROOT\USB");
        foreach (string name in root?.GetSubKeyNames() ?? [])
        {
            using var device = root.OpenSubKey(name);
            if (device?.GetValue("HardwareID") is string[] ids && ids.Contains(UsbipDevice, StringComparer.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    /// <summary>
    /// Штатная программа удаления или null. Сами драйвер не вычищаем: HidHide стоит фильтром
    /// у клавиатуры и мыши, и без своего деинсталлятора они перестали бы работать.
    /// </summary>
    public static (string File, string Arguments)? FindUninstaller(string product)
    {
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            using var list = machine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
            foreach (string name in list?.GetSubKeyNames() ?? [])
            {
                using var key = list.OpenSubKey(name);
                if (key?.GetValue("DisplayName") is not string title || !title.Contains(product, StringComparison.OrdinalIgnoreCase)) continue;
                // Скрытые записи — части установщика, у которого есть своя, видимая.
                if (key.GetValue("SystemComponent") is 1) continue;
                if (key.GetValue("WindowsInstaller") is 1) return ("msiexec.exe", $"/x {name}");
                if (key.GetValue("UninstallString") is string command && Command().Match(command) is { Success: true } match)
                    return (match.Groups["file"].Value, match.Groups["args"].Value);
            }
        }
        return null;
    }

    [GeneratedRegex("""^\s*(?:"(?<file>[^"]+)"|(?<file>.+?\.exe))\s*(?<args>.*)$""", RegexOptions.IgnoreCase)]
    private static partial Regex Command();
}
