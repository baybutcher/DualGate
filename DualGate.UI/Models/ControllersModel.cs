using System.Collections.ObjectModel;
using DS4Windows;
using DS4WinWPF;
using DS4WinWPF.DS4Forms.ViewModels;

namespace DualGate.Models;

/// <summary>Список подключённых контроллеров и имён профилей. Все методы — из UI-потока.</summary>
public sealed class ControllersModel
{
    private readonly ProfileList profiles;
    private volatile ControllerItem[] snapshot = [];

    public ControllersModel(ProfileList profiles)
    {
        this.profiles = profiles;
        ProfileNames = ReadNames();
        profiles.ProfileListCol.CollectionChanged += (_, _) => RefreshProfiles();
    }

    /// <summary>Изменились контроллеры, их заряд, цвет или профиль.</summary>
    public event Action Changed;

    /// <summary>Изменился список профилей.</summary>
    public event Action ProfilesChanged;

    public ObservableCollection<ControllerItem> Items { get; } = [];
    public List<string> ProfileNames { get; private set; }

    /// <summary>Копия списка для фоновых потоков.</summary>
    public ControllerItem[] Snapshot => snapshot;

    public void RaiseChanged() => Changed?.Invoke();

    public void RefreshHaptics()
    {
        foreach (var item in Items) item.RefreshHaptics();
    }

    public void Update(CompositeDeviceModel[] models)
    {
        for (int i = Items.Count - 1; i >= 0; i--)
        {
            if (Array.IndexOf(models, Items[i].Model) >= 0) continue;
            Items[i].Detach();
            Items.RemoveAt(i);
        }
        for (int i = 0; i < models.Length; i++)
        {
            if (i < Items.Count && Items[i].Model == models[i]) continue;
            Items.Insert(i, new ControllerItem(models[i], this));
        }
        snapshot = [.. Items];
        RaiseChanged();
    }

    /// <summary>Профиль переименован: контроллеры, которые его используют, должны помнить новое имя.</summary>
    public void ProfileRenamed(string oldName, string newName)
    {
        for (int i = 0; i < ControlService.MAX_DS4_CONTROLLER_COUNT; i++)
        {
            if (Global.ProfilePath[i] == oldName) Global.ProfilePath[i] = newName;
            if (Global.OlderProfilePath[i] == oldName) Global.OlderProfilePath[i] = newName;
        }
        foreach (var item in Items)
        {
            if (item.Model.SelectedProfile != oldName) continue;
            item.Model.SelectedProfile = newName;
            if (item.LinkProfile)
            {
                Global.changeLinkedProfile(item.Id, newName);
                Global.SaveLinkedProfiles();
            }
        }
        RefreshProfiles();
        Global.Save();
    }

    private void RefreshProfiles()
    {
        ProfileNames = ReadNames();
        foreach (var item in Items) item.SyncProfiles();
        ProfilesChanged?.Invoke();
        RaiseChanged();
    }

    private List<string> ReadNames() => profiles.ProfileListCol.Select(p => p.Name).ToList();
}
