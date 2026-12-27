using System.Collections.ObjectModel;
using System.Management;
using System.Runtime.InteropServices;
using DS4Windows;
using DualGate.Models;
using DS4WinWPF;
using DS4WinWPF.DS4Control;
using DS4WinWPF.DS4Forms.ViewModels;
using Microsoft.UI.Dispatching;
using CoreApp = DS4WinWPF.App;
using Timer = System.Timers.Timer;

namespace DualGate.Services;

/// <summary>
/// Всё, что работает без окна: служба контроллеров, таймеры, автопрофили, подключение устройств,
/// сон Windows, уведомления. Главное окно может быть уничтожено (программа в трее), хост — нет.
/// </summary>
public sealed partial class Host
{
    private const uint WM_ENDSESSION = 0x0016, WM_COPYDATA = 0x004A, WM_DEVICECHANGE = 0x0219;
    private const int DeviceArrival = 0x8000, DeviceRemoved = 0x8004;
    private const int HotplugDelay = 2000;
    private const int PowerSuspend = 4, PowerResume = 7;
    private static readonly Guid HidGuid = new("4D1E55B2-F16F-11CF-88CB-001111000030");

    public static Host Current { get; private set; }
    public static ControlService Hub => CoreApp.rootHub;

    private readonly DispatcherQueue ui;
    private readonly TrayIcon tray;
    private readonly ControllerListViewModel controllerList;
    private readonly AutoProfileHolder autoProfiles;
    private readonly object hotplugLock = new();
    private readonly object timerLock = new();
    private static readonly SemaphoreSlim serverGate = new(1);

    private readonly ControllerHider hider = new(Hub);

    private Timer hotkeysTimer, autoProfilesTimer;
    private bool hotkeysOn, autoProfilesOn;
    private ManagementEventWatcher powerWatcher;
    private IntPtr deviceNotification;
    private int hotplugCount;
    private bool hotplugRunning;
    private bool wasRunningBeforeSleep;
    private bool stopped;

    public ProfileList Profiles { get; } = new();
    public AutoProfileChecker AutoChecker { get; }
    public AutoProfilesViewModel AutoProfiles { get; }

    /// <summary>Сохранённые автопрофили в порядке проверки.</summary>
    public ObservableCollection<AutoProfileEntity> AutoRules => autoProfiles.AutoProfileColl;
    public CurrentOutDeviceViewModel OutputSlots { get; }
    public ControllersModel Controllers { get; }

    /// <summary>Служба сейчас запускается или останавливается.</summary>
    public bool Busy { get; private set; }

    /// <summary>Изменилось <see cref="Busy"/> или состояние службы. Приходит в UI-потоке.</summary>
    public event Action StateChanged;

    /// <summary>Изменился список контроллеров, их заряд или профили. Приходит в UI-потоке.</summary>
    public event Action ControllersChanged;

    /// <summary>Просьба закрыть программу (команда другой копии).</summary>
    public event Action ExitRequested;

    public Host(DispatcherQueue dispatcher, TrayIcon trayIcon)
    {
        Current = this;
        ui = dispatcher;
        tray = trayIcon;

        string autoFile = Path.Combine(Global.appdatapath, "Auto Profiles.xml");
        if (!File.Exists(autoFile)) Global.CreateAutoProfiles(autoFile);

        Profiles.Refresh();
        controllerList = new ControllerListViewModel(Hub, Profiles);
        Controllers = new ControllersModel(Profiles);
        Controllers.Changed += () => ControllersChanged?.Invoke();
        hider.Attach();
        GyroMemory.Attach(ui);
        controllerList.ControllerCol.CollectionChanged += (_, _) => PostControllers();

        autoProfiles = new AutoProfileHolder();
        AutoChecker = new AutoProfileChecker(autoProfiles);
        AutoProfiles = new AutoProfilesViewModel(autoProfiles, Profiles);
        OutputSlots = new CurrentOutDeviceViewModel(Hub, Hub.OutputslotMan);

        CreateTimers();
        Hub.ServiceStarted += (_, _) =>
        {
            if (Global.SwipeProfiles) SetHotkeys(true);
            CheckAutoProfiles();
        };
        Hub.PreServiceStop += (_, _) => SetHotkeys(false);
        Hub.RunningChanged += (_, _) => ui.TryEnqueue(() => StateChanged?.Invoke());
        AutoChecker.RequestServiceChange += (sender, state) => ui.TryEnqueue(() => _ = SetServiceAsync(state));
        autoProfiles.AutoProfileColl.CollectionChanged += (_, _) => CheckAutoProfiles();
        AppLogger.TrayIconLog += (_, e) => ui.TryEnqueue(() => Notify(e.Data, e.Warning));

        Dsx = new DsxServer(Hub);
        Dsx.StateChanged += () => ui.TryEnqueue(() => AppSettings.Current.Raise(nameof(AppSettings.DsxStatus)));
        UpdateDsx();

        tray.MessageHook = OnWindowMessage;
        if (!Util.RegisterNotify(tray.Handle, HidGuid, ref deviceNotification))
            Log.Add(Loc.Get("Ui.HotplugFailed"), warning: true);
        Task.Run(WatchPower); // подключение к WMI небыстрое
    }

    /// <summary>Показывает сообщение внизу главного окна, если оно открыто.</summary>
    public void Notice(string text) => App.Current.Window?.ShowNotice("DualGate", text);

    /// <summary>Сообщение из любого потока: в открытом окне, а из трея — уведомлением Windows.</summary>
    public void ShowMessage(string text, bool warning) => ui.TryEnqueue(() =>
    {
        Notice(text);
        Notify(text, warning);
    });

    /// <summary>Приём команд игровых модов DSX.</summary>
    public DsxServer Dsx { get; }

    public void UpdateDsx()
    {
        if (UiState.Current.DsxMods) Dsx.Start(UiState.Current.DsxPort);
        else Dsx.Stop();
    }

    // ---- Служба ----

    /// <summary>Включение службы сразу после старта программы.</summary>
    public Task StartupAsync() => RunBusy(() =>
    {
        Thread.Sleep(1000);
        Hub.Start();
    });

    public Task ToggleServiceAsync() => SetServiceAsync(!Hub.running);

    public Task SetServiceAsync(bool run) => RunBusy(() =>
    {
        if (Hub.running == run) return;
        if (run) Hub.Start();
        else Hub.Stop(immediateUnplug: true);
    });

    /// <summary>«Скрыть контроллер». Отметку в HidHide поставит или снимет запуск службы, когда найдёт контроллер.</summary>
    public async Task SetHidingAsync(string mac, ConnectionType connection, bool on)
    {
        ControllerHider.SetHidden(mac, connection, on);
        while (Busy) await Task.Delay(100);
        await RestartServiceAsync();
    }

    public Task RestartServiceAsync() => RunBusy(() =>
    {
        if (!Hub.running) return;
        Hub.Stop();
        Hub.Start();
    });

    private async Task RunBusy(Action action)
    {
        if (Busy) return;
        Busy = true;
        StateChanged?.Invoke();
        try
        {
            await Task.Run(action);
        }
        catch (Exception ex)
        {
            Log.Add(ex.Message, warning: true);
            App.WriteCrashLog("Service", ex);
        }
        finally
        {
            Busy = false;
            StateChanged?.Invoke();
        }
    }

    /// <summary>Установка драйвера: на это время служба остановлена, после — заново смотрим, что установлено.</summary>
    public async Task WithServiceStoppedAsync(Func<Task> action)
    {
        while (Busy) await Task.Delay(100);
        bool wasRunning = Hub.running;
        await SetServiceAsync(false);
        await action();
        Drivers.Refresh();
        Global.RefreshHidHideInfo();
        Global.RefreshFakerInputInfo();
        if (wasRunning) await SetServiceAsync(true);
        StateChanged?.Invoke();
    }

    /// <summary>Включает или выключает сервер OSC либо UDP. Не в потоке окна и по одному, в порядке нажатий.</summary>
    public static async Task ChangeServerAsync(Action change)
    {
        await serverGate.WaitAsync();
        try
        {
            await Task.Run(change);
        }
        catch (Exception ex)
        {
            Log.Add(ex.Message, warning: true); // например, порт занят
        }
        finally
        {
            serverGate.Release();
        }
    }

    public static void SwitchUdpServer(bool on)
    {
        if (on) Hub.ChangeUDPStatus(true);
        else Hub.ChangeMotionEventStatus(false);
        Thread.Sleep(200);
        if (on) Hub.ChangeMotionEventStatus(true);
        else Hub.ChangeUDPStatus(false);
    }

    /// <summary>Останавливает службу и сохраняет настройки. Повторный вызов ничего не делает.</summary>
    public void Shutdown()
    {
        ProfileHaptics.Flush();
        if (stopped) return;
        stopped = true;

        SetHotkeys(false);
        lock (timerLock)
        {
            autoProfilesOn = false;
            autoProfilesTimer.Stop();
        }
        Util.UnregisterNotify(deviceNotification);
        powerWatcher?.Dispose();
        Dsx.Dispose();

        Task.Run(() =>
        {
            if (!Hub.running) return;
            Hub.Stop(immediateUnplug: true);
            Hub.ShutDown();
        }).Wait(TimeSpan.FromSeconds(15)); // зависший драйвер не должен мешать закрыть программу
        Global.Save();
    }

    // ---- Контроллеры ----

    private void PostControllers()
    {
        // Коллекция меняется в потоке службы: снимок делаем здесь же, в интерфейс уходит копия.
        var snapshot = controllerList.ControllerCol.OrderBy(i => i.DevIndex).ToArray();
        ui.TryEnqueue(() => Controllers.Update(snapshot));
    }

    /// <summary>Новое имя профиля нужно всем, кто помнит старое: контроллерам и автопрофилям.</summary>
    public void ProfileRenamed(string oldName, string newName)
    {
        Controllers.ProfileRenamed(oldName, newName);
        bool changed = false;
        foreach (var entry in autoProfiles.AutoProfileColl)
        {
            for (int i = 0; i < entry.ProfileNames.Length; i++)
            {
                if (entry.ProfileNames[i] != oldName) continue;
                entry.ProfileNames[i] = newName;
                changed = true;
            }
        }
        if (changed) SaveAutoProfiles();
    }

    /// <summary>Включает профиль на подключённом контроллере.</summary>
    public void SelectProfile(int slot, string name)
    {
        var item = Controllers.Items.FirstOrDefault(c => c.Index == slot);
        if (item is not null) item.ProfileIndex = item.Profiles.IndexOf(name);
    }

    public void SaveAutoProfiles() => autoProfiles.Save(Path.Combine(Global.appdatapath, "Auto Profiles.xml"));

    // ---- Таймеры ----

    private void CreateTimers()
    {
        hotkeysTimer = new Timer(20) { AutoReset = false };
        hotkeysTimer.Elapsed += (_, _) =>
        {
            try
            {
                if (Global.SwipeProfiles) CheckSwipes();
            }
            finally
            {
                lock (timerLock)
                    if (hotkeysOn) hotkeysTimer.Start();
            }
        };

        autoProfilesTimer = new Timer(1000) { AutoReset = false };
        autoProfilesTimer.Elapsed += (_, _) =>
        {
            try
            {
                AutoChecker.Process();
            }
            finally
            {
                lock (timerLock)
                    if (autoProfilesOn) autoProfilesTimer.Start();
            }
        };
    }

    public void SetHotkeys(bool on)
    {
        lock (timerLock)
        {
            if (hotkeysOn == (on && Hub.running)) return;
            hotkeysOn = on && Hub.running;
            if (hotkeysOn) hotkeysTimer.Start();
            else hotkeysTimer.Stop();
        }
    }

    private void CheckAutoProfiles()
    {
        lock (timerLock)
        {
            bool needed = autoProfiles.AutoProfileColl.Count > 0;
            if (needed == autoProfilesOn) return;
            autoProfilesOn = AutoChecker.Running = needed;
            if (needed) autoProfilesTimer.Start();
            else autoProfilesTimer.Stop();
        }
    }

    /// <summary>Свайп двумя пальцами по тачпаду: влево и вправо меняют профиль, касание показывает текущий.</summary>
    private void CheckSwipes()
    {
        foreach (var item in Controllers.Snapshot)
        {
            string slide = Hub.TouchpadSlide(item.Index);
            int step = slide switch { "left" => -1, "right" => 1, _ => 0 };
            if (step != 0) ui.TryEnqueue(() => item.StepProfile(step));
            if (slide.Contains('t')) ui.TryEnqueue(() => Notify(item.UsingProfileText, warning: false));
        }
    }

    // ---- Уведомления ----

    private void Notify(string text, bool warning)
    {
        if (App.Current.IsWindowActive) return;
        if (Global.Notifications == 2 || (Global.Notifications == 1 && warning)) tray.ShowNotification(text, warning);
    }

    // ---- Сообщения Windows ----

    private IntPtr? OnWindowMessage(uint message, IntPtr wParam, IntPtr lParam)
    {
        switch (message)
        {
            case WM_DEVICECHANGE:
                if (Global.runHotPlug && wParam.ToInt64() is DeviceArrival or DeviceRemoved) QueueHotplug();
                return null;
            case WM_COPYDATA:
                IpcCommands.Handle(lParam, this, controllerList);
                return 1;
            case WM_ENDSESSION when wParam != IntPtr.Zero:
                Shutdown(); // Windows выключается: после возврата процесс могут убить
                return 0;
            default:
                return null;
        }
    }

    private void QueueHotplug()
    {
        lock (hotplugLock)
        {
            hotplugCount++;
            if (hotplugRunning) return;
            hotplugRunning = true;
        }
        Util.LogAssistBackgroundTask(Task.Run(ProcessHotplug));
    }

    private void ProcessHotplug()
    {
        try
        {
            Hub.UpdateHidHiddenAttributes();
            while (true)
            {
                lock (hotplugLock)
                {
                    if (hotplugCount == 0)
                    {
                        hotplugRunning = false;
                        return;
                    }
                    hotplugCount = 0;
                }
                Thread.Sleep(HotplugDelay);
                Hub.HotPlug();
            }
        }
        catch
        {
            lock (hotplugLock) hotplugRunning = false; // иначе новые устройства больше не заметим
            throw;
        }
    }

    internal void RequestExit() => ExitRequested?.Invoke();

    private void WatchPower()
    {
        try
        {
            var scope = new ManagementScope(@"root\CIMV2");
            scope.Connect();
            powerWatcher = new ManagementEventWatcher(scope, new WqlEventQuery { EventClassName = "Win32_PowerManagementEvent" });
            powerWatcher.EventArrived += OnPowerEvent;
            powerWatcher.Start();
        }
        catch (Exception ex) when (ex is COMException or ManagementException or UnauthorizedAccessException)
        {
            powerWatcher = null;
            Log.Add(Loc.Get("Ui.PowerFailed"), warning: true);
        }
    }

    private void OnPowerEvent(object sender, EventArrivedEventArgs e)
    {
        switch (Convert.ToInt32(e.NewEvent.GetPropertyValue("EventType")))
        {
            case PowerSuspend:
                DS4LightBar.shuttingdown = true;
                Hub.suspending = true;
                if (Hub.running)
                {
                    Hub.Stop(immediateUnplug: true);
                    wasRunningBeforeSleep = true;
                    Thread.Sleep(1000);
                }
                break;

            case PowerResume:
                DS4LightBar.shuttingdown = false;
                Hub.suspending = false;
                if (!wasRunningBeforeSleep) break;
                wasRunningBeforeSleep = false;
                Hub.LogDebug(Loc.Get("WakeupFromSuspend"));
                ui.TryEnqueue(() => _ = RunBusy(() =>
                {
                    Thread.Sleep(5000); // дать Bluetooth и USB проснуться
                    Hub.Start();
                }));
                break;
        }
    }
}