using System.Runtime.InteropServices;
using DS4Windows;
using DS4Windows.InputDevices;
using DS4WinWPF.DS4Control;

namespace DualGate.Services;

/// <summary>Геймпад, который есть в Windows сейчас.</summary>
/// <param name="Hidden">Скрыт в HidHide. null — узнать не удалось: HidHide открыт другой программой.</param>
public sealed record SystemGamepad(string Id, string Name, string Hardware, bool Virtual, bool? Hidden);

/// <summary>
/// Список геймпадов Windows. Берётся из дерева устройств, сами устройства не открываются:
/// скрытое в HidHide открыть нельзя, а занятое не хочется трогать.
/// </summary>
public static class SystemGamepads
{
    private const uint FilterEnumerator = 0x1, FilterPresent = 0x100;

    /// <summary>Номера всех подключённых геймпадов: по ним видно, что список изменился.</summary>
    public static List<string> Ids() => [.. Present().Where(IsGamepad)];

    public static List<SystemGamepad> Read()
    {
        var hidden = HiddenIds();
        return [.. Ids().Select(id => Describe(id, hidden)).OrderBy(g => g.Virtual).ThenBy(g => g.Name)];
    }

    private static SystemGamepad Describe(string id, HashSet<string> hidden)
    {
        string parent = Parent(id);
        bool isVirtual = IsVirtual(id);
        var (vendor, product) = XusbDevice.NumbersOf(id);
        // Драйвер Xbox One и Series даёт всем геймпадам общий номер, настоящий — у USB-устройства выше.
        string above = parent;
        for (int i = 0; i < 3 && (vendor, product) == (0x045E, 0x02FF); i++, above = Parent(above))
        {
            var numbers = XusbDevice.NumbersOf(above);
            if (numbers.Vendor != 0) (vendor, product) = numbers;
        }
        // У Bluetooth номер устройства начинается с номера службы: {00001124-...} или {00001812-...}.
        bool bluetooth = id.StartsWith(@"HID\{0000", StringComparison.OrdinalIgnoreCase);

        string link = isVirtual ? "USB - Virtual" : bluetooth ? "BT" : "USB";
        string name = $"{NameOf(vendor, product) ?? Reported(parent) ?? Reported(id) ?? Loc.Get("Ui.UnknownGamepad")} ({link})";

        bool? isHidden = hidden is null ? null : hidden.Contains(id) || hidden.Contains(parent);
        return new SystemGamepad(id, name, $"VID {vendor:X4} · PID {product:X4}", isVirtual, isHidden);
    }

    private static string NameOf(int vendor, int product) => (vendor, product) switch
    {
        (0x054C, 0x05C4 or 0x09CC or 0x0BA0) => "PS4 Controller",
        (0x054C, 0x0CE6) => "DualSense Wireless Controller",
        (0x054C, 0x0DF2) => "DualSense Edge Wireless Controller",
        (0x054C, 0x0268) => "PS3 Controller",
        (0x045E, 0x028E or 0x028F or 0x0719 or 0x02A1) => "Xbox 360 Controller",
        (0x045E, 0x0B12 or 0x0B13) => "Xbox Series Controller",
        (0x045E, 0x02D1 or 0x02DD or 0x02E0 or 0x02EA or 0x02FD or 0x0B20) => "Xbox One Controller",
        (0x045E, _) => "Xbox Controller",
        (0x057E, 0x2009) => "Switch Pro Controller",
        (0x057E, 0x2069) => "Switch 2 Pro Controller",
        (0x057E, 0x2006) => "Joy-Con (L)",
        (0x057E, 0x2007) => "Joy-Con (R)",
        _ => null,
    };

    private static string Reported(string id)
    {
        string name = Global.GetStringDeviceProperty(id, NativeMethods.DEVPKEY_Device_BusReportedDeviceDesc);
        return string.IsNullOrWhiteSpace(name) ? null : name;
    }

    private static string Parent(string id) => Global.GetStringDeviceProperty(id, NativeMethods.DEVPKEY_Device_Parent) ?? "";

    /// <summary>
    /// Виртуальное устройство держится прямо на программном драйвере (ROOT). У настоящего до ROOT тоже можно дойти
    /// (ROOT\ACPI_HAL — сама материнская плата), но раньше встретится её шина.
    /// </summary>
    private static bool IsVirtual(string id)
    {
        for (string next = id; next.Length > 0; next = Parent(next))
        {
            if (next.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase) || next.StartsWith("ACPI", StringComparison.OrdinalIgnoreCase)) return false;
            if (next.StartsWith(@"ROOT\", StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    // Назначение из описания HID: страница 1, 4 — джойстик, 5 — геймпад.
    private static bool IsGamepad(string id) =>
        Global.GetStringArrayDeviceProperty(id, NativeMethods.DEVPKEY_Device_HardwareIds)?.Any(h =>
            h.Equals("HID_DEVICE_UP:0001_U:0004", StringComparison.OrdinalIgnoreCase)
            || h.Equals("HID_DEVICE_UP:0001_U:0005", StringComparison.OrdinalIgnoreCase)) == true;

    private static HashSet<string> HiddenIds()
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!Global.hidHideInstalled) return ids;
        using var hidHide = new HidHideAPIDevice();
        if (!hidHide.IsOpen()) return null;
        if (hidHide.GetActiveState()) ids.UnionWith(hidHide.GetBlacklist().Where(id => id.Length > 0));
        return ids;
    }

    private static string[] Present()
    {
        if (CM_Get_Device_ID_List_SizeW(out uint length, "HID", FilterEnumerator | FilterPresent) != 0 || length == 0) return [];
        var buffer = new char[length];
        return CM_Get_Device_ID_ListW("HID", buffer, length, FilterEnumerator | FilterPresent) == 0
            ? new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries)
            : [];
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_Device_ID_List_SizeW(out uint length, string filter, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_Device_ID_ListW(string filter, [Out] char[] buffer, uint length, uint flags);
}
