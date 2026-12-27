using DS4Windows;
using DS4WinWPF.DS4Control;

namespace DualGate.Services;

/// <summary>
/// «Скрыть контроллер»: у каждого геймпада свой выбор, отдельно для Bluetooth и провода.
/// Через HidHide программа сама отмечает настоящие контроллеры. Если его нет, ядро открывает геймпад монопольно.
/// Отметка ставится до появления виртуального контроллера: заметив его, другие программы (Steam)
/// заново смотрят список устройств и настоящий уже не находят. Переподключать его не нужно.
/// </summary>
public sealed class ControllerHider(ControlService hub)
{
    private static List<string> Marked => UiState.Current.HiddenDevices;
    private static Dictionary<string, bool> Choices => UiState.Current.HidePads;

    private static string Key(string mac, ConnectionType connection) => $"{mac}|{connection}";

    /// <summary>
    /// Выбор для этого подключения. Пока его нет, берётся выбор того же геймпада для другого подключения.
    /// </summary>
    public static bool IsHidden(string mac, ConnectionType connection)
    {
        lock (Choices)
        {
            if (Choices.TryGetValue(Key(mac, connection), out bool hide)) return hide;
            foreach (var (key, value) in Choices)
                if (key.StartsWith(mac + "|", StringComparison.OrdinalIgnoreCase)) return value;
            return UiState.Current.HideNewPads ?? Global.UseExclusiveMode;
        }
    }

    public static void SetHidden(string mac, ConnectionType connection, bool hide)
    {
        lock (Choices)
        {
            Choices[Key(mac, connection)] = hide;
            UiState.Current.HideNewPads = hide;
            Apply();
        }
    }

    /// <summary>Запоминает выбор при первом подключении: дальше Bluetooth и провод настраиваются раздельно.</summary>
    private static bool Remember(string mac, ConnectionType connection)
    {
        lock (Choices)
        {
            bool hide = IsHidden(mac, connection);
            if (Choices.TryAdd(Key(mac, connection), hide)) Apply();
            return hide;
        }
    }

    // Общая настройка ядра включает монопольный доступ там, где нет HidHide. Кому он нужен, решает ExclusiveFilter.
    private static void Apply()
    {
        UiState.Current.HideNewPads ??= Global.UseExclusiveMode;
        Global.UseExclusiveMode = UiState.Current.HideNewPads.Value || Choices.ContainsValue(true);
        UiState.Current.Save();
    }

    /// <summary>Ядро вызывает это для каждого найденного контроллера, пока виртуального ещё нет.</summary>
    public void Attach()
    {
        DS4Devices.ExclusiveFilter = IsHidden;
        DS4Devices.PostDS4Init += device =>
        {
            bool hide = Remember(device.getMacAddress(), device.getConnectionType());
            if (!Global.hidHideInstalled) return;
            var ids = device.HidDevice.InstanceIds; // у Xbox их несколько: игры находят его разными путями
            if (hide) Hide(ids);
            else Reveal(ids);
            hub.UpdateHidHideAttributes(); // чтобы карточка сразу показала, что контроллер скрыт
        };
    }

    /// <summary>Снимает отметку, если её ставила эта программа, а не пользователь.</summary>
    private static void Reveal(IReadOnlyList<string> ids)
    {
        ids = [.. ids.Where(id => Marked.Contains(id, StringComparer.OrdinalIgnoreCase))];
        if (ids.Count == 0) return;
        using var hidHide = new HidHideAPIDevice();
        if (!hidHide.IsOpen())
        {
            ReportBusy();
            return;
        }
        var list = Read(hidHide);
        list.RemoveAll(other => ids.Contains(other, StringComparer.OrdinalIgnoreCase));
        if (!hidHide.SetBlacklist(list))
        {
            ReportBusy();
            return;
        }
        Marked.RemoveAll(other => ids.Contains(other, StringComparer.OrdinalIgnoreCase));
        UiState.Current.Save();
    }

    private void Hide(IReadOnlyList<string> ids)
    {
        ids = [.. ids.Where(id => !string.IsNullOrEmpty(id))];
        if (ids.Count == 0) return;
        hub.CheckHidHidePresence(); // сначала разрешаем себе видеть скрытое
        using var hidHide = new HidHideAPIDevice();
        if (!hidHide.IsOpen())
        {
            ReportBusy();
            return;
        }
        if (!hidHide.GetActiveState()) hidHide.SetActiveState(true);

        var list = Read(hidHide);
        ids = [.. ids.Except(list, StringComparer.OrdinalIgnoreCase)];
        if (ids.Count == 0) return;
        if (!hidHide.SetBlacklist([.. list, .. ids]))
        {
            ReportBusy();
            return;
        }
        Log.Add(Loc.Format("Ui.HiddenInHidHide", ids[0]));
        Marked.AddRange(ids.Except(Marked, StringComparer.OrdinalIgnoreCase).ToList());
        UiState.Current.Save();
    }

    // Пустой список приходит одной пустой строкой; записанная обратно, она обрывает список, и отметка теряется.
    private static List<string> Read(HidHideAPIDevice hidHide) => [.. hidHide.GetBlacklist().Where(id => id.Length > 0)];

    private static void ReportBusy()
    {
        string text = Loc.Get("Ui.HidHideBusy");
        Log.Add(text, warning: true);
        Host.Current.ShowMessage(text, warning: true);
    }
}
