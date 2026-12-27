using DS4Windows;
using DS4Windows.InputDevices;
using DualGate.Services;
using DS4WinWPF.DS4Forms.ViewModels;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;
using Windows.UI;

namespace DualGate.Models;

/// <summary>Подключённый контроллер для карточки и меню трея. Обёртка над моделью ядра, живёт в UI-потоке.</summary>
public sealed partial class ControllerItem : ObservableModel
{
    private readonly DispatcherQueue ui = DispatcherQueue.GetForCurrentThread();
    private readonly ControllersModel owner;
    private bool syncing;
    private int shownOutput;
    private const int LastStep = 8;

    public ControllerItem(CompositeDeviceModel model, ControllersModel owner)
    {
        Model = model;
        this.owner = owner;
        shownOutput = OutputIndex;
        Model.SelectedIndexChanged += OnProfileIndexChanged;
        Model.LightColorChanged += OnLightChanged;
        Model.BatteryStateChanged += OnModelChanged;
        Model.IdTextChanged += OnModelChanged;
        Device.SyncChange += OnModelChanged;
    }

    public void Detach()
    {
        Model.SelectedIndexChanged -= OnProfileIndexChanged;
        Model.LightColorChanged -= OnLightChanged;
        Model.BatteryStateChanged -= OnModelChanged;
        Model.IdTextChanged -= OnModelChanged;
        Device.SyncChange -= OnModelChanged;
    }

    /// <summary>
    /// Сколько частей карточки уже построено. Страница добавляет по одной на кадр:
    /// вся карточка разом замораживала окно, когда подключался контроллер.
    /// </summary>
    public int BuildStep { get; private set; }

    public bool BuildNext()
    {
        if (BuildStep == LastStep) return false;
        BuildStep++;
        Raise(nameof(BuildStep));
        return true;
    }

    public static bool Ready(int step, int part) => step >= part;

    public CompositeDeviceModel Model { get; }
    public DS4Device Device => Model.Device;

    public int Index => Model.DevIndex;
    public int Number => Model.DisplayDevIndex;
    public string Name => Device.DisplayName;
    public string Id => Device.MacAddress;
    public string ConnectionGlyph => Device.ConnectionType == ConnectionType.BT ? "\uE702" : "\uE88E";

    public string ConnectionName => Device.ConnectionType switch
    {
        ConnectionType.BT => "Bluetooth",
        ConnectionType.SONYWA => "Sony WA",
        _ => "USB",
    };

    public string Title => $"{Name} ({Id})";
    public string AccessText => Model.IsExclusiveText;
    public string AccessGlyph => Device.CurrentExclusiveStatus == DS4Device.ExclusiveStatus.Shared ? "\uE785" : "\uE72E";
    public string LatencyText => Loc.Format("Ui.InputDelay", Device.Latency);
    public bool Slow => Device.Latency > Device.getWarnInterval();

    public int Battery => Device.Battery;
    public string BatteryText => Model.BatteryState;
    public bool Charging => Device.Charging;

    public bool CanDisconnect => Device.Synced && !Device.Charging && Device.ConnectionType != ConnectionType.USB;

    public List<string> Profiles => owner.ProfileNames;
    public string ProfileName => Model.SelectedProfile;
    public string UsingProfileText =>
        string.Format(DS4WinWPF.Properties.Resources.UsingProfile, Number, Model.SelectedProfile, Device.Battery);

    // ComboBox присылает -1, пока меняется список: такое значение профиль не трогает.
    public int ProfileIndex
    {
        get => Model.SelectedIndex;
        set
        {
            if (value >= 0 && value < Profiles.Count) Model.SelectedIndex = value;
        }
    }

    public bool LinkProfile
    {
        get => Model.LinkedProfile;
        set
        {
            Model.LinkedProfile = value;
            Raise();
        }
    }

    /// <summary>Подсветки у Xbox нет.</summary>
    public bool HasLight => Device is not XboxDevice;

    /// <summary>Без HidHide геймпад скрывают монопольным доступом, а драйвер Xbox такого не умеет.</summary>
    public bool CanHide => Device is not XboxDevice || Global.hidHideInstalled;

    /// <summary>Скрыт ли сам геймпад от игр. Смена перезапускает службу.</summary>
    public bool Hide
    {
        get => ControllerHider.IsHidden(Id, Device.ConnectionType);
        set
        {
            if (value != Hide) _ = Host.Current.SetHidingAsync(Id, Device.ConnectionType, value);
        }
    }

    private static readonly List<OutContType> OutputTypes = [OutContType.None, .. OutContTypeExtensions.All];

    public List<string> Outputs { get; } = [.. OutputTypes.Select(t => t == OutContType.None ? Loc.Get("Ui.NoEmulation") : Names.Of(t))];

    /// <summary>Виртуальный геймпад. Записывается в сам профиль.</summary>
    public int OutputIndex
    {
        get => Global.DinputOnly[Index] ? 0 : OutputTypes.IndexOf(Global.OutContType[Index]);
        set
        {
            // Профиль загружается в фоне: сравниваем с последним выбором, а не с тем, что уже включено.
            if (value < 0 || value == shownOutput || ProfileIndex < 0) return;
            shownOutput = value;
            ProfileActions.SetOutput(Host.Current.Profiles.ProfileListCol[ProfileIndex], OutputTypes[value]);
        }
    }

    /// <summary>Общая ширина списков профиля и эмуляции: по самой длинной надписи.</summary>
    public double ChoiceWidth
    {
        get
        {
            var text = new TextBlock();
            double Measure(string name)
            {
                text.Text = name;
                text.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
                return text.DesiredSize.Width;
            }
            const double frame = 12 + 38 + 4; // поля и стрелка списка
            return Math.Min(320, Math.Ceiling(Profiles.Concat(Outputs).Max(Measure)) + frame);
        }
    }

    public string OutputTip => Loc.Get(OutputIndex > 0 && !Drivers.Usbip && OutputTypes[OutputIndex].NeedsUsbip() ? "Ui.PadNeedsUsbip" : "Ui.EmulationTip");

    public bool Expanded
    {
        get => !UiState.Current.CollapsedPads.Contains(Id);
        set
        {
            if (value == Expanded) return;
            if (value) UiState.Current.CollapsedPads.Remove(Id);
            else UiState.Current.CollapsedPads.Add(Id);
            UiState.Current.Save();
        }
    }

    public bool UseCustomColor
    {
        get => Light.useCustomLed;
        set
        {
            if (value == UseCustomColor) return;
            Light.useCustomLed = Model.UseCustomColor = value;
            AppSettings.Current.SaveSoon();
            RaiseLight();
            LightOpen = value;
        }
    }

    /// <summary>Раскрыта ли палитра своей подсветки.</summary>
    public bool LightOpen
    {
        get => lightOpen;
        set
        {
            if (value == lightOpen) return;
            lightOpen = value;
            Raise(nameof(LightOpen));
        }
    }

    private bool lightOpen;

    public Color CustomColor
    {
        get => ToColor(Light.m_CustomLed);
        set
        {
            if (CustomColor == value) return;
            Model.UpdateCustomLightColor(value);
            AppSettings.Current.SaveSoon();
        }
    }

    private LightbarDS4WinInfo Light => Global.LightbarSettingsInfo[Index].ds4winSettings;

    private static Color ToColor(DS4Color color) => Color.FromArgb(255, color.red, color.green, color.blue);

    public void Disconnect() => Model.RequestDisconnect();

    /// <summary>Следующий или предыдущий профиль по кругу.</summary>
    public void StepProfile(int step)
    {
        int count = Profiles.Count;
        if (count > 0) Model.SelectedIndex = (Math.Max(0, Model.SelectedIndex) + step + count) % count;
    }

    /// <summary>Список профилей изменился: номер выбранного мог сдвинуться, а сам профиль — исчезнуть.</summary>
    public void SyncProfiles()
    {
        int index = Profiles.IndexOf(Model.SelectedProfile);
        if (Profiles.Count > 0 && index != Model.SelectedIndex)
        {
            syncing = true;
            Model.SelectedIndex = Math.Max(0, index);
            syncing = false;
        }
        if (Profiles.Count > 0 && index < 0) Model.ChangeSelectedProfile();
        Raise(nameof(Profiles));
        Raise(nameof(ChoiceWidth));
        Raise(nameof(ProfileIndex));
    }

    /// <summary>Задержка меняется постоянно, поэтому её перечитывает открытая вкладка.</summary>
    public void RefreshLatency()
    {
        Raise(nameof(LatencyText));
        Raise(nameof(Slow));
    }

    private void OnProfileIndexChanged(object sender, EventArgs e)
    {
        if (syncing) return;
        Model.ChangeSelectedProfile();
        AppSettings.Current.SaveSoon();
        Raise(nameof(ProfileIndex));
        RaiseLight();
        owner.RaiseChanged();
    }

    /// <summary>Настройки вибрации профиля могли измениться.</summary>
    public void RefreshHaptics() => Raise(nameof(OutputTip));

    private void RaiseLight()
    {
        Raise(nameof(UseCustomColor));
        Raise(nameof(CustomColor));
    }

    // Цвет меняется непрерывно, пока двигают палитру: остальное (подсказка в трее, заряд) не трогаем.
    // Сюда же приходит перечитанный профиль, а с ним мог смениться виртуальный геймпад.
    private void OnLightChanged(object sender, EventArgs e) => ui.TryEnqueue(() =>
    {
        RaiseLight();
        Raise(nameof(OutputTip));
        if (shownOutput == OutputIndex) return;
        shownOutput = OutputIndex;
        Raise(nameof(OutputIndex));
    });

    private void OnModelChanged(object sender, EventArgs e) => ui.TryEnqueue(() =>
    {
        RaiseLight();
        Raise(nameof(Battery));
        Raise(nameof(BatteryText));
        Raise(nameof(Charging));
        Raise(nameof(Title));
        Raise(nameof(AccessText));
        Raise(nameof(AccessGlyph));
        Raise(nameof(CanDisconnect));
        owner.RaiseChanged();
    });
}
