using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using DS4Windows;
using DS4WinWPF;
using Microsoft.UI.Dispatching;

namespace DualGate.Services;

/// <summary>
/// Настройки программы для привязки в XAML. Сами значения хранит ядро (<see cref="Global"/>) в обычном
/// Profiles.xml, поэтому они общие с прежней версией DS4Windows. Запись на диск — через секунду после правки.
/// </summary>
public sealed partial class AppSettings : INotifyPropertyChanged
{
    public static AppSettings Current { get; } = new();

    private DispatcherQueueTimer saveTimer;

    public event PropertyChangedEventHandler PropertyChanged;

    private AppSettings() { }

    // Приложение
    public string Language { get => Global.UseLang; set => Set(Global.UseLang, value ?? "", v => Global.UseLang = v); }
    public int ThemeIndex { get => (int)Global.UseCurrentTheme; set => SetIndex(ThemeIndex, value, v => Global.UseCurrentTheme = (AppThemeChoice)v); }
    public int IconIndex { get => (int)Global.UseIconChoice; set => SetIndex(IconIndex, value, v => Global.UseIconChoice = (TrayIconChoice)v); }
    public bool StartMinimized { get => Global.StartMinimized; set => Set(StartMinimized, value, v => Global.StartMinimized = v); }

    public bool MinimizeToTaskbar { get => Global.MinToTaskbar; set => Set(MinimizeToTaskbar, value, v => Global.MinToTaskbar = v); }
    public bool CloseMinimizes { get => Global.CloseMini; set => Set(CloseMinimizes, value, v => Global.CloseMini = v); }
    public int NotificationsIndex { get => Global.Notifications; set => SetIndex(NotificationsIndex, value, v => Global.Notifications = v, nameof(NotifyAll)); }
    public bool ProfileChangedNotification { get => Global.ProfileChangedNotification; set => Set(ProfileChangedNotification, value, v => Global.ProfileChangedNotification = v); }

    public int ProcessPriorityIndex
    {
        get => Global.ProcessPriority;
        set
        {
            const int high = 2, realtime = 3;
            if (value == realtime && !Global.IsAdministrator())
            {
                Host.Current.Notice(Loc.Get("RealTimeNoAdmin"));
                value = high;
                Raise();
            }
            SetIndex(Global.ProcessPriority, value, v => Global.ProcessPriority = v);
            using var process = Process.GetCurrentProcess();
            if (value >= 0) process.PriorityClass = DS4WinWPF.DS4Forms.MainWindow.ProcessPriorityClasses[value];
        }
    }

    // Автозапуск: ярлык в «Автозагрузке» или задача планировщика (с правами администратора)
    public bool RunAtStartup
    {
        get => runAtStartup;
        set
        {
            if (runAtStartup == value) return;
            _ = ChangeStartupAsync(value, runAsTask && value, () =>
            {
                if (value) StartupMethods.WriteStartProgEntry();
                else
                {
                    StartupMethods.DeleteStartProgEntry();
                    if (QueryTask()) StartupMethods.DeleteTaskEntry();
                }
            });
        }
    }

    public int RunAsIndex
    {
        get => runAsTask ? 1 : 0;
        set
        {
            if (value < 0 || value == RunAsIndex || !runAtStartup) return;
            _ = ChangeStartupAsync(true, value == 1, () =>
            {
                if (value == 1)
                {
                    StartupMethods.WriteTaskEntry();
                    StartupMethods.DeleteStartProgEntry();
                }
                else
                {
                    StartupMethods.DeleteTaskEntry();
                    StartupMethods.WriteStartProgEntry();
                }
            });
        }
    }

    /// <summary>Задачу планировщика может создать только администратор.</summary>
    public bool CanWriteTask => Global.IsAdministrator();

    // Контроллеры
    public bool SwipeProfiles { get => Global.SwipeProfiles; set => Set(SwipeProfiles, value, v => { Global.SwipeProfiles = v; Host.Current.SetHotkeys(v); }); }
    public bool DisconnectBTAtStop { get => Global.DCBTatStop; set => Set(DisconnectBTAtStop, value, v => Global.DCBTatStop = v); }
    public bool QuickCharge { get => Global.QuickCharge; set => Set(QuickCharge, value, v => Global.QuickCharge = v); }
    public bool FlashWhenLate { get => Global.FlashWhenLate; set => Set(FlashWhenLate, value, v => Global.FlashWhenLate = v); }
    public double FlashWhenLateAt { get => Global.FlashWhenLateAt; set => SetNumber(FlashWhenLateAt, value, v => Global.FlashWhenLateAt = (int)v); }

    private static ControlServiceDeviceOptions Devices => Global.DeviceOptions;
    public bool SupportDS4 { get => Devices.DS4DeviceOpts.Enabled; set => Set(SupportDS4, value, v => { Devices.DS4DeviceOpts.Enabled = v; Devices.Known |= ControllerKinds.DS4; }); }
    public bool SupportDualSense { get => Devices.DualSenseOpts.Enabled; set => Set(SupportDualSense, value, v => { Devices.DualSenseOpts.Enabled = v; Devices.Known |= ControllerKinds.DualSense; }); }
    public bool SupportSwitchPro { get => Devices.SwitchProDeviceOpts.Enabled; set => Set(SupportSwitchPro, value, v => { Devices.SwitchProDeviceOpts.Enabled = v; Devices.Known |= ControllerKinds.SwitchPro; }); }
    public bool SupportJoyCon { get => Devices.JoyConDeviceOpts.Enabled; set => Set(SupportJoyCon, value, v => { Devices.JoyConDeviceOpts.Enabled = v; Devices.Known |= ControllerKinds.JoyCon; }); }
    public bool SupportDS3 { get => Devices.DS3DeviceOpts.Enabled; set => Set(SupportDS3, value, v => { Devices.DS3DeviceOpts.Enabled = v; Devices.Known |= ControllerKinds.DS3; }); }
    public bool SupportXbox { get => Devices.XboxDeviceOpts.Enabled; set => Set(SupportXbox, value, v => { Devices.XboxDeviceOpts.Enabled = v; Devices.Known |= ControllerKinds.Xbox; }); }

    /// <summary>Поддержка включилась сама: геймпад этой модели подключили впервые.</summary>
    public void OnSupportTurnedOn()
    {
        string[] names = [nameof(SupportDS4), nameof(SupportDualSense), nameof(SupportSwitchPro), nameof(SupportJoyCon), nameof(SupportDS3), nameof(SupportXbox)];
        foreach (string name in names) Raise(name);
        SaveSoon();
    }

    public bool SupportVirtual { get => Global.UseMoonlight; set => Set(SupportVirtual, value, v => { Global.UseMoonlight = v; Host.Current.Notice(Loc.Get("Ui.RestartNeeded")); }); }
    public bool SupportVirtualAdvanced { get => Global.UseAdvancedMoonlight; set => Set(SupportVirtualAdvanced, value, v => { Global.UseAdvancedMoonlight = v; Host.Current.Notice(Loc.Get("Ui.RestartNeeded")); }); }
    public bool VerboseLog { get => Devices.VerboseLogMessages; set => Set(VerboseLog, value, v => Devices.VerboseLogMessages = v); }

    // Обновления: ядро хранит период в часах, 0 — проверка выключена
    public bool CheckUpdates { get => Global.CheckWhen > 0; set => Set(CheckUpdates, value, v => Global.CheckWhen = v ? 24 : 0, nameof(CheckEvery), nameof(CheckEveryUnit)); }

    public double CheckEvery
    {
        get => Global.CheckWhen >= 24 ? Global.CheckWhen / 24 : Math.Max(1, Global.CheckWhen);
        set => SetNumber(CheckEvery, value, v => Global.CheckWhen = ToHours((int)v, CheckEveryUnit), nameof(CheckEveryUnit));
    }

    public int CheckEveryUnit
    {
        get => Global.CheckWhen is > 0 and < 24 ? 0 : 1;
        set => SetIndex(CheckEveryUnit, value, v => Global.CheckWhen = ToHours((int)CheckEvery, v), nameof(CheckEvery));
    }

    private static int ToHours(int amount, int unit) => unit == 1 ? amount * 24 : Math.Clamp(amount, 1, 23);

    // Серверы
    public bool UseOscServer { get => Global.isUsingOSCServer(); set => Set(UseOscServer, value, v => { Global.setUsingOSCServer(v); _ = Host.ChangeServerAsync(() => Host.Hub.ChangeOSCListenerStatus(v)); }); }
    public double OscServerPort { get => Global.getOSCServerPortNum(); set => SetNumber(OscServerPort, value, v => Global.setOSCServerPort((int)v)); }
    public bool InterpretOscMonitoring { get => Global.isInterpretingOscMonitoring(); set => Set(InterpretOscMonitoring, value, Global.setInterpretingOscMonitoring); }
    public bool UseOscSender { get => Global.isUsingOSCSender(); set => Set(UseOscSender, value, v => { Global.setUsingOSCSender(v); _ = Host.ChangeServerAsync(() => Host.Hub.ChangeOSCSenderStatus(v)); }); }
    public string OscSenderAddress { get => Global.getOSCSenderAddress(); set => Set(OscSenderAddress, value ?? "", Global.setOSCSenderAddress); }
    public double OscSenderPort { get => Global.getOSCSenderPortNum(); set => SetNumber(OscSenderPort, value, v => Global.setOSCSenderPort((int)v)); }

    public bool UseUdpServer
    {
        get => Global.isUsingUDPServer();
        set => Set(UseUdpServer, value, v => { Global.setUsingUDPServer(v); _ = Host.ChangeServerAsync(() => Host.SwitchUdpServer(v)); }, nameof(UdpSmoothingActive));
    }

    public string UdpAddress { get => Global.getUDPServerListenAddress(); set => Set(UdpAddress, value ?? "", Global.setUDPServerListenAddress); }
    public double UdpPort { get => Global.getUDPServerPortNum(); set => SetNumber(UdpPort, value, v => Global.setUDPServerPort((int)v)); }
    public bool UdpSmoothing { get => Global.UseUDPSeverSmoothing; set => Set(UdpSmoothing, value, v => Global.UseUDPSeverSmoothing = v, nameof(UdpSmoothingActive)); }
    public double UdpMinCutoff { get => Global.UDPServerSmoothingMincutoff; set => SetNumber(UdpMinCutoff, value, v => Global.UDPServerSmoothingMincutoff = v); }
    public double UdpBeta { get => Global.UDPServerSmoothingBeta; set => SetNumber(UdpBeta, value, v => Global.UDPServerSmoothingBeta = v); }

    // Игровые моды DSX
    public bool DsxMods { get => UiState.Current.DsxMods; set => Set(DsxMods, value, v => { UiState.Current.DsxMods = v; ApplyDsx(); }); }
    public double DsxPort { get => UiState.Current.DsxPort; set => SetNumber(DsxPort, value, v => { UiState.Current.DsxPort = (int)v; ApplyDsx(); }); }
    public string DsxStatus => Host.Current.Dsx.State switch
    {
        DsxState.Listening => Loc.Format("Ui.DsxListening", DsxPort),
        DsxState.PortBusy => Loc.Format("Ui.DsxPortBusy", DsxPort),
        _ => Loc.Get("Ui.DsxOff"),
    };

    private static void ApplyDsx()
    {
        UiState.Current.Save();
        Host.Current.UpdateDsx();
    }

    // Прочее
    public bool UseCustomSteamFolder { get => Global.UseCustomSteamFolder; set => Set(UseCustomSteamFolder, value, v => Global.UseCustomSteamFolder = v); }

    public string CustomSteamFolder
    {
        get => Global.CustomSteamFolder ?? "";
        set
        {
            if (string.IsNullOrEmpty(value) || Directory.Exists(value)) Set(CustomSteamFolder, value ?? "", v => Global.CustomSteamFolder = v);
            else
            {
                Host.Current.Notice(Loc.Format("Ui.FolderNotFound", value));
                Raise();
            }
        }
    }

    public string FakeExeName { get => Global.FakeExeName ?? ""; set => Set(FakeExeName, (value ?? "").Trim(), ChangeFakeExe); }
    public bool AutoRevertDefault { get => Global.AutoProfileRevertDefaultProfile; set => Set(AutoRevertDefault, value, v => Global.AutoProfileRevertDefaultProfile = v); }
    public bool AutoDebugMessages { get => Host.Current.AutoChecker.AutoProfileDebugLogLevel > 0; set => Set(AutoDebugMessages, value, v => Host.Current.AutoChecker.AutoProfileDebugLogLevel = v ? 1 : 0); }
    public int AutoSwitchNotifyIndex { get => (int)Global.autoProfileSwitchNotifyChoice; set => SetIndex(AutoSwitchNotifyIndex, value, v => Global.autoProfileSwitchNotifyChoice = (AutoProfileDisplayProfileSwitchChoices)v); }

    // Производные значения для видимости карточек
    public bool NotifyAll => NotificationsIndex == 2;
    public bool UdpSmoothingActive => UseUdpServer && UdpSmoothing;

    public void Raise([CallerMemberName] string name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    /// <summary>Отложенная запись Profiles.xml, чтобы ползунки и поля не писали файл на каждое изменение.</summary>
    public void SaveSoon()
    {
        if (saveTimer is null)
        {
            saveTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
            saveTimer.Interval = TimeSpan.FromSeconds(1);
            saveTimer.IsRepeating = false;
            saveTimer.Tick += (_, _) => Global.Save();
        }
        saveTimer.Start();
    }

    // Перегрузок без also быть не должно: also1 тогда попадает в name, и страница не узнаёт о самом свойстве.
    private void Set<T>(T old, T value, Action<T> apply, string also1 = null, string also2 = null, [CallerMemberName] string name = null) =>
        Apply(old, value, apply, name, also1, also2);

    // ComboBox при пересоздании страницы присылает -1 — такое значение не сохраняем.
    private void SetIndex(int old, int value, Action<int> apply, string also1 = null, [CallerMemberName] string name = null)
    {
        if (value >= 0) Apply(old, value, apply, name, also1);
    }

    // Очищенный NumberBox присылает NaN — возвращаем в поле прежнее число.
    private void SetNumber(double old, double value, Action<double> apply, string also1 = null, [CallerMemberName] string name = null)
    {
        if (double.IsFinite(value)) Apply(old, value, apply, name, also1);
        else Raise(name);
    }

    private void Apply<T>(T old, T value, Action<T> apply, params string[] names)
    {
        if (EqualityComparer<T>.Default.Equals(old, value)) return;
        apply(value);
        foreach (string name in names)
            if (name is not null) Raise(name);
        SaveSoon();
    }

    private static bool QueryTask()
    {
        try
        {
            return StartupMethods.HasTaskEntry();
        }
        catch (COMException)
        {
            return false; // служба планировщика отключена
        }
    }

    // Планировщик и ярлыки Windows отвечают по 70 мс и дольше: читаем их один раз при запуске,
    // меняем в фоне по очереди, а на странице сразу показываем новое значение.
    private bool runAtStartup, runAsTask;
    private Task startupWork = Task.CompletedTask;

    public Task LoadStartupAsync() => startupWork = ReadStartupAsync();

    private async Task ReadStartupAsync()
    {
        var (shortcut, task) = await Task.Run(() => (StartupMethods.HasStartProgEntry(), QueryTask()));
        ShowStartup(shortcut || task, task);
    }

    private Task ChangeStartupAsync(bool enabled, bool asTask, Action change)
    {
        ShowStartup(enabled, asTask);
        return startupWork = RunAfterAsync(startupWork);

        async Task RunAfterAsync(Task previous)
        {
            await previous;
            try
            {
                await Task.Run(change);
            }
            catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException)
            {
                Host.Current.Notice(ex.Message);
                Log.Add(ex.Message, warning: true);
                await ReadStartupAsync(); // не вышло — показываем, как есть на самом деле
            }
        }
    }

    private void ShowStartup(bool enabled, bool asTask)
    {
        runAtStartup = enabled;
        runAsTask = asTask;
        Raise(nameof(RunAtStartup));
        Raise(nameof(RunAsIndex));
    }

    // Копия exe под другим именем: игры, которые проверяют имя процесса, её не узнают.
    private static void ChangeFakeExe(string name)
    {
        string old = Global.FakeExeName;
        Global.FakeExeName = name;
        string current = Path.GetFileNameWithoutExtension(Global.exelocation);
        try
        {
            if (!string.IsNullOrEmpty(old) && !old.Equals(current, StringComparison.OrdinalIgnoreCase))
                foreach (string ext in FakeExeFiles) File.Delete(Path.Combine(Global.exedirpath, old + ext));

            if (name.Length > 0 && !name.Equals(current, StringComparison.OrdinalIgnoreCase))
                foreach (string ext in FakeExeFiles)
                {
                    string source = Path.Combine(Global.exedirpath, current + ext);
                    if (File.Exists(source)) File.Copy(source, Path.Combine(Global.exedirpath, name + ext), overwrite: true);
                }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Host.Current.Notice(ex.Message);
            Log.Add(ex.Message, warning: true);
        }
    }

    // .pri — ресурсы интерфейса WinUI, их ищут по имени exe.
    private static readonly string[] FakeExeFiles = [".exe", ".pri"];
}