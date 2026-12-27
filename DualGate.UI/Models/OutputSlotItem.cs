using DS4Windows;
using DualGate.Services;
using DS4WinWPF.DS4Control;
using DS4WinWPF.DS4Forms.ViewModels;
using Microsoft.UI.Dispatching;

namespace DualGate.Models;

/// <summary>Строка таблицы виртуальных слотов. События ядра приходят из потока службы.</summary>
public sealed partial class OutputSlotItem : ObservableModel
{
    private readonly DispatcherQueue ui = DispatcherQueue.GetForCurrentThread();
    private readonly SlotDeviceEntry entry;

    public OutputSlotItem(SlotDeviceEntry entry, int number)
    {
        this.entry = entry;
        Number = number;
        entry.CurrentTypeChanged += OnChanged;
        entry.DesiredTypeChanged += OnChanged;
        entry.BoundInputChanged += OnChanged;
        entry.XInputSlotNumChanged += OnChanged;
        entry.InputSlotDisplayStringChanged += OnChanged;
    }

    public void Detach()
    {
        entry.CurrentTypeChanged -= OnChanged;
        entry.DesiredTypeChanged -= OnChanged;
        entry.BoundInputChanged -= OnChanged;
        entry.XInputSlotNumChanged -= OnChanged;
        entry.InputSlotDisplayStringChanged -= OnChanged;
    }

    private OutSlotDevice Device => entry.OutSlotDevice;

    public int Number { get; }
    public string Input => entry.InputSlotDisplayString;
    public string CurrentType => Device.OutputDevice is null ? Loc.Get("Ui.SlotEmpty") : entry.CurrentType;
    public string RequestedType => IsPermanent ? entry.DesiredType : Loc.Get("Dynamic");
    public string XInput => Device.OutputDevice is Xbox360OutDevice && entry.DisplayXInputSlotNum ? entry.XInputSlotNum : "";
    public bool IsActive => entry.BoundInput;

    public bool IsPermanent => Device.CurrentReserveStatus == OutSlotDevice.ReserveStatus.Permanent;
    public bool IsAttached => Device.CurrentAttachedStatus == OutSlotDevice.AttachedStatus.Attached;

    /// <summary>Для постоянного слота тип уже известен, спрашивать не нужно.</summary>
    public bool KnowsType => IsPermanent && Device.PermanentType != OutContType.None;

    public void Plug(OutContType type, bool permanent)
    {
        Device.CurrentType = type;
        Device.CurrentReserveStatus = permanent ? OutSlotDevice.ReserveStatus.Permanent : OutSlotDevice.ReserveStatus.Dynamic;
        if (permanent) Device.PermanentType = type;
        entry.RequestPlugin();
        RaiseAll();
    }

    public void PlugKnown()
    {
        Device.CurrentType = Device.PermanentType;
        entry.RequestPlugin();
    }

    public void Unplug() => entry.RequestUnplug();

    public void SetPermanent(bool permanent)
    {
        if (permanent == IsPermanent) return;
        if (permanent && Device.PermanentType == OutContType.None) Device.PermanentType = Device.CurrentType;
        entry.ReserveChoice = permanent ? 1 : 0;
        entry.ApplyChanges();
        entry.Dirty = false;
        RaiseAll();
    }

    private void OnChanged(object sender, EventArgs e) => ui.TryEnqueue(RaiseAll);
}
