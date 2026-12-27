using System.ComponentModel;
using System.Diagnostics;
using DS4Windows;
using DS4Windows.Usbip;
using DualGate.Services;
using DualGate.Views;
using DS4WinWPF;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using CoreApp = DS4WinWPF.App;

namespace DualGate;

public partial class App : Application
{
    // Второй экземпляр мешал бы первому управлять контроллерами.
    // У проверочного запуска с --data имя своё, он идёт рядом с рабочей программой.
    private const string OwnName = "DualGate";

    // Откуда взять настройки при первом запуске: сначала прежнее имя этой программы, потом DS4Windows и её форки.
    private static readonly string[] OldNames = ["DS4Windows.WinUI", "DS4Windows"];
    private static bool ownData = true; // false — запуск с --data, чужие настройки не берём
    private static string instanceName = OwnName;

    private static AppSettings Settings => AppSettings.Current;

    private DispatcherQueue dispatcher;
    private EventWaitHandle showSignal;
    private RegisteredWaitHandle showWait;
    private MainWindow window; // null, пока программа в трее
    private MainWindow parked; // спрятанное в трей, ждёт показа
    private TrayIcon tray;
    private TrayMenu trayMenu;
    private UiTimer hiddenEditorTimer, exitTimer;
    private Host host;
    private Timer collectTimer;
    private MemoryTrimmer trimmer;
    private (int Percent, bool Charging)? shownBattery; // самый разряженный геймпад; null — геймпадов нет
    private bool exiting;

    public static new App Current => (App)Application.Current;

    public MainWindow Window => window;
    public bool IsWindowActive => window?.IsActive == true;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) => WriteCrashLog(e.Message, e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            WriteCrashLog("AppDomain", e.ExceptionObject as Exception);
            if (e.IsTerminating) CoreApp.rootHub?.PrepareAbort(); // убрать виртуальные контроллеры
        };
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs launchArgs)
    {
        dispatcher = DispatcherQueue.GetForCurrentThread();
        DispatcherShutdownMode = DispatcherShutdownMode.OnExplicitShutdown; // жить в трее без окон
        ElevationBrushes.Fix(Resources);
#if DEBUG
        MemoryLog.Start();
#endif
        Log.Initialize(dispatcher);
        Loc.Initialize();

        string[] args = UseDataFolder(Environment.GetCommandLineArgs()[1..]);
        var parser = new ArgumentParser();
        parser.Parse(args);
        if (await RunCommandAsync(parser) || !TakeInstance())
        {
            Exit();
            return;
        }

        try
        {
            TakeOldSettings();
            StartCore(parser);
            if (!await PrepareConfigAsync())
            {
                Exit();
                return;
            }
            SetTaskbarDefault();
            // Без драйвера эмуляции программа бесполезна: вкладку с ним показываем, даже если просили стартовать в трее.
            bool showDrivers = parser.Driverinstall || !Drivers.Ready;
            if (showDrivers) DualGate.MainWindow.OpenDriversFirst();
            // «-m» передаёт только автозагрузка. Запустили сами — окно открывается всегда.
            StartUi(startMinimized: !showDrivers && parser.Mini && Settings.StartMinimized);
        }
        catch (Exception ex)
        {
            WriteCrashLog("Startup", ex);
            throw;
        }

        // Чтобы вкладка настроек открывалась сразу.
        _ = Settings.LoadStartupAsync();
        _ = Task.Run(Loc.AvailableLanguages);

        CoreApp.rootHub.LogDebug($"Running as {(Global.IsAdministrator() ? "Admin" : "User")}");
        if (Global.hidHideInstalled) CoreApp.rootHub.CheckHidHidePresence();
        CoreApp.rootHub.LoadPermanentSlotsConfig();
        if (!Drivers.Ready)
            Log.Add(Loc.Get("Ui.DriverMissing"), warning: true);
        if (!parser.Stop) await host.StartupAsync();
        await Updates.CheckOnStartAsync();
    }

    /// <summary>
    /// В старой программе кнопка сворачивания по умолчанию убирает окно в трей. Здесь — в панель задач,
    /// в трей уводит закрытие. Включаем один раз: выключенную потом настройку не трогаем.
    /// </summary>
    private static void SetTaskbarDefault()
    {
        if (UiState.Current.TaskbarDefaultSet) return;
        Settings.MinimizeToTaskbar = UiState.Current.TaskbarDefaultSet = true;
        UiState.Current.Save();
    }

    /// <summary>
    /// <c>--data папка</c>: своя папка настроек вместо %APPDATA%\DualGate.
    /// Нужна, чтобы проверять программу, не трогая рабочие профили.
    /// </summary>
    private static string[] UseDataFolder(string[] args)
    {
        int index = Array.IndexOf(args, "--data");
        if (index < 0 || index + 1 >= args.Length) return args;
        ownData = false;
        Global.appDataPpath = Path.GetFullPath(args[index + 1]);
        UiState.Folder = Path.Combine(Global.appDataPpath, "ui");
        instanceName += "-test";
        return [.. args[..index], .. args[(index + 2)..]];
    }

    /// <summary>Служебные запуски, которым основное окно не нужно. true — всё сделано, можно выходить.</summary>
    private static async Task<bool> RunCommandAsync(ArgumentParser parser)
    {
        if (parser.HasErrors) return true;
        if (parser.ReenableDevice)
        {
            DS4Devices.reEnableDevice(parser.DeviceInstanceId);
            return true;
        }
        if (parser.Runtask)
        {
            StartupMethods.LaunchOldTask();
            return true;
        }
        if (parser.Command)
        {
            IpcCommands.Send(parser.CommandArgs);
            return true;
        }
        return false;
    }

    /// <summary>
    /// Испорченный ControllerConfigs.xml (пустой или из одних нулей после сбоя питания) ядро не может ни прочитать,
    /// ни дополнить и падает при сохранении параметров контроллера. Откладываем его в сторону — ядро создаст новый.
    /// </summary>
    private static void RepairControllerConfigs()
    {
        string file = Path.Combine(Global.appdatapath, "ControllerConfigs.xml");
        if (!File.Exists(file)) return;
        try
        {
            if (System.Xml.Linq.XDocument.Load(file).Root?.Name == "Controllers") return;
        }
        catch (System.Xml.XmlException) { }
        catch (IOException) { return; }

        try
        {
            File.Move(file, file + ".bad", overwrite: true);
            Log.Add($"ControllerConfigs.xml is damaged, moved to {file}.bad", warning: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Add(ex.Message, warning: true);
        }
    }

    /// <summary>
    /// Настройки свои, отдельно от DS4Windows и её форков: с общей папкой программы затирают друг другу профили.
    /// При первом запуске берём копию прежних, сами они остаются на месте.
    /// </summary>
    private static void TakeOldSettings()
    {
        if (!ownData) return;

        const string stateFile = "ui.json";
        string state = Path.Combine(UiState.Folder, stateFile);
        if (!File.Exists(state) && FindOld(UiState.Folder, stateFile) is { } oldState)
        {
            Directory.CreateDirectory(UiState.Folder);
            File.Copy(Path.Combine(oldState, stateFile), state);
        }

        // По «Auto Profiles.xml» ядро узнаёт папку настроек.
        string target = Global.appDataPpath;
        if (Directory.Exists(target) || FindOld(target, "Auto Profiles.xml") is not { } source) return;

        // Копия собирается рядом и переименовывается, чтобы не остаться наполовину.
        string temp = target + ".new";
        if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            string name = Path.GetRelativePath(source, file);
            if (name.StartsWith("Logs" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
            string copy = Path.Combine(temp, name);
            Directory.CreateDirectory(Path.GetDirectoryName(copy));
            File.Copy(file, copy);
        }
        Directory.Move(temp, target);
    }

    /// <summary>Папка с прежним именем рядом с новой, в которой есть нужный файл.</summary>
    private static string FindOld(string folder, string file) => OldNames
        .Select(name => Path.Combine(Path.GetDirectoryName(folder), name))
        .FirstOrDefault(old => File.Exists(Path.Combine(old, file)));

    private bool TakeInstance()
    {
        // Второй запуск не создаёт второй значок, а показывает уже открытое окно.
        try
        {
            showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, instanceName, out bool isFirst);
            if (!isFirst)
            {
                showSignal.Set();
                return false;
            }
        }
        catch (UnauthorizedAccessException)
        {
            return false; // уже работает копия с правами администратора
        }
        showWait = ThreadPool.RegisterWaitForSingleObject(showSignal,
            (_, _) => dispatcher.TryEnqueue(ShowWindow), null, Timeout.Infinite, executeOnlyOnce: false);
        return true;
    }

    private void StartCore(ArgumentParser parser)
    {
        using (var process = Process.GetCurrentProcess())
        {
            try
            {
                process.PriorityClass = ProcessPriorityClass.High;
            }
            catch (Win32Exception) { }

            // Обычный приоритет ввода-вывода и страниц, даже если родитель запустил нас с пониженным.
            IntPtr normalIo = 2, normalPage = 5;
            Util.NtSetInformationProcess(process.Handle, Util.PROCESS_INFORMATION_CLASS.ProcessIoPriority, ref normalIo, 4);
            Util.NtSetInformationProcess(process.Handle, Util.PROCESS_INFORMATION_CLASS.ProcessPagePriority, ref normalPage, 4);
        }

        Util.timeBeginPeriod(1); // паузы короче 16 мс
        Drivers.Refresh();
        UsbipBus.Register(() => Drivers.UseUsbip, () => Drivers.Usbip);
        ControlService.HideWithHidHide = true; // отмечает контроллеры ControllerHider

        // Служба создаётся в отдельном потоке: она не должна привязаться к потоку интерфейса.
        var thread = new Thread(() =>
        {
            CoreApp.rootHub = new ControlService(parser);
            DS4Windows.Program.rootHub = CoreApp.rootHub;
        }) { IsBackground = true };
        thread.Start();
        thread.Join();

        CreateHttpClient();
        collectTimer = new Timer(_ => GC.Collect(0, GCCollectionMode.Forced, blocking: false), null, 30000, 30000);
    }

    private static void CreateHttpClient()
    {
        CoreApp.requestClient = new HttpClient();
        CoreApp.requestClient.DefaultRequestHeaders.Add("User-Agent", "DualGate");
    }

    /// <summary>Находит или создаёт папку настроек и загружает их. false — пользователь отказался выбирать место.</summary>
    private static async Task<bool> PrepareConfigAsync()
    {
        Global.FindConfigLocation();
        bool firstRun = Global.firstRun;
        if (firstRun)
        {
            Loc.SetLanguage(Loc.SystemLanguage);
            string folder = await SetupWindow.ShowFirstRunAsync();
            if (folder is null) return false;
            Directory.CreateDirectory(folder);
            Global.SaveWhere(folder);
        }

        Directory.CreateDirectory(Path.Combine(Global.appdatapath, "Profiles"));
        Directory.CreateDirectory(Path.Combine(Global.appdatapath, "Logs"));
        _ = new LoggerHolder(CoreApp.rootHub);
        Log.Attach(CoreApp.rootHub);
        CoreApp.rootHub.LogDebug($"DualGate version {Global.exeversion}");
        CoreApp.rootHub.LogDebug($"DualGate Assembly Architecture: {(Environment.Is64BitProcess ? "x64" : "x86")}");
        CoreApp.rootHub.LogDebug($"OS Version: {Environment.OSVersion}");
        CoreApp.rootHub.LogDebug($"OS Product Name: {Util.GetOSProductName()}");
        CoreApp.rootHub.LogDebug($"OS Release ID: {Util.GetOSReleaseId()}");

        string settingsFile = Path.Combine(Global.appdatapath, "Profiles.xml");
        bool existed = File.Exists(settingsFile);
        bool loaded = Global.Load();
        if (firstRun && !existed)
        {
            Global.UseLang = Loc.SystemLanguage;
            if (!Global.Save()) throw new IOException($"Cannot write {settingsFile}");
            Global.SaveAsNewProfile(0, "Default");
            for (int i = 0; i < ControlService.MAX_DS4_CONTROLLER_COUNT; i++)
                Global.ProfilePath[i] = Global.OlderProfilePath[i] = "Default";
        }
        else if (!loaded)
        {
            Log.Add(Loc.Format("Ui.LogConfigError", settingsFile), warning: true);
        }

        if (!Global.LoadActions()) Global.CreateStdActions();
        RepairControllerConfigs();
        if (Global.outputKBMMapping is null)
        {
            // Служба создаёт таблицу клавиш сама, но назначать клавиши можно и до её запуска.
            Global.InitOutputKBMMapping(DS4Windows.DS4Control.VirtualKBMFactory.GetFallbackHandlerIdentifier());
            Global.outputKBMMapping.PopulateConstants();
            Global.outputKBMMapping.PopulateMappings();
        }
        Global.LoadLinkedProfiles();
        Loc.SetLanguage(Settings.Language);
        return true;
    }

    private void StartUi(bool startMinimized)
    {
        tray = new TrayIcon(IconFile(), "DualGate", ShowWindow, ShowTrayMenu, ExitApp);
        tray.TaskbarThemeChanged += () => { if (Settings.IconIndex == 4) UpdateTrayIcon(); };
        host = new Host(dispatcher, tray);
        host.ControllersChanged += OnControllersChanged;
        OnControllersChanged(); // подсказка, пока геймпадов нет
        host.ExitRequested += ExitApp;
        Settings.PropertyChanged += OnSettingChanged;
        Global.DeviceOptions.TurnedOn += (_, _) => dispatcher.TryEnqueue(Settings.OnSupportTurnedOn);
        IpcCommands.Publish(TrayIcon.WindowClass);
        trimmer = new MemoryTrimmer(dispatcher);

        // Свёрнутый запуск — всегда в трей, окно создаётся при первом открытии. Свернуть только что созданное окно
        // в панель задач нельзя: WinUI, не успев его построить, падает.
        if (startMinimized) trimmer.Schedule();
        else ShowWindow();
    }

    public ElementTheme Theme => Settings.ThemeIndex switch
    {
        1 => ElementTheme.Light,
        2 => ElementTheme.Dark,
        _ => ElementTheme.Default,
    };

    public void ShowWindow()
    {
        if (exiting || host is null) return;
        trimmer.Cancel();
        hiddenEditorTimer?.Stop();
#if DEBUG
        MemoryLog.InTray = false;
#endif
        if (window is null && parked is not null)
        {
            (window, parked) = (parked, null);
            window.Unpark();
        }
        else if (window is null)
        {
            window = new MainWindow();
            window.AppWindow.Closing += OnWindowClosing;
            window.AppWindow.Changed += OnWindowChanged;
        }
        window.BringToFront();
    }

    /// <summary>
    /// В трее от окна остаётся пустая оболочка: память страниц и редактора программа не держит.
    /// Открытый редактор ждёт 30 секунд, потом его правки отменяются.
    /// </summary>
    public void HideToTray()
    {
#if DEBUG
        MemoryLog.InTray = true;
#endif
        if (window?.IsEditing == true)
        {
            window.AppWindow.Hide();
            hiddenEditorTimer ??= new UiTimer(TimeSpan.FromSeconds(30), CloseHiddenEditor);
            hiddenEditorTimer.Start();
        }
        else
        {
            CloseWindow();
        }
        trimmer.Schedule();
    }

    public void ExitApp()
    {
        if (exiting) return;
        exiting = true;
        trimmer.Cancel();
        hiddenEditorTimer?.Stop();
        if (window?.IsEditing == true)
        {
            // У открытого редактора идут таймеры, и выход вместе с ним иногда ронял WinUI: сначала закрываем его.
            window.CancelEditors();
            dispatcher.TryEnqueue(DispatcherQueuePriority.Low, Finish);
        }
        else
        {
            Finish();
        }
    }

    private void Finish()
    {
        CloseWindow();
        parked?.CloseForGood();
        host.Shutdown();
        Util.timeEndPeriod(1);
        collectTimer.Dispose();
        showWait.Unregister(null);
        showSignal.Dispose();
        IpcCommands.Unpublish();
        tray.Dispose();
        trayMenu?.Close();
        NLog.LogManager.Shutdown();

        // WinUI ещё разбирает закрытое окно; выход в тот же миг иногда заканчивался её сбоем.
        exitTimer = new UiTimer(TimeSpan.FromMilliseconds(300), Exit);
        exitTimer.Start();
    }

    private void CloseHiddenEditor()
    {
        hiddenEditorTimer.Stop();
        if (window is null || window.AppWindow.IsVisible) return;
        window.CancelEditors();
        CloseWindow();
        trimmer.Schedule();
    }

    private void CloseWindow()
    {
        if (window is null) return;
        window.Park();
        (parked, window) = (window, null);
    }

    private void OnWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        // Закрывать окно прямо из его же обработчика нельзя — откладываем.
        args.Cancel = true;
        dispatcher.TryEnqueue(async () =>
        {
            if (window is null) return;
            if (window.IsEditing) await window.CloseEditorAsync();
            else if (Settings.CloseMinimizes) HideToTray();
            else if (host.Controllers.Items.Count == 0 || await window.ConfirmExitAsync()) ExitApp();
        });
    }

    private void OnWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (sender.Presenter is not OverlappedPresenter presenter) return;

        if (presenter.State == OverlappedPresenterState.Minimized)
        {
            if (Settings.MinimizeToTaskbar) return;
            dispatcher.TryEnqueue(() =>
            {
                // Показ спрятанного окна тоже сообщает «свёрнуто», а к этому времени оно уже развёрнуто.
                if (presenter.State == OverlappedPresenterState.Minimized) HideToTray();
            });
        }
        // Развёрнутое окно не запоминаем: программа всегда открывается обычным.
        else if (args.DidSizeChange && presenter.State == OverlappedPresenterState.Restored) window?.RememberSize();
    }

    private void OnSettingChanged(object sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AppSettings.ThemeIndex):
                window?.ApplyTheme();
                break;
            case nameof(AppSettings.IconIndex):
                UpdateTrayIcon();
                break;
            case nameof(AppSettings.Language):
                // Строки подставляются при загрузке XAML, поэтому страницы нужно пересоздать.
                Loc.SetLanguage(Settings.Language);
                OnControllersChanged(); // подсказка значка
                dispatcher.TryEnqueue(() => window?.Reload());
                break;
        }
    }

    // ---- Трей ----

    private string IconFile() => Path.Combine(AppContext.BaseDirectory, "Assets", Settings.IconIndex switch
    {
        2 => "DualGate - White.ico",
        3 => "DualGate - Black.ico",
        _ => "DualGate.ico",
    });

    private void UpdateTrayIcon()
    {
        if (Settings.IconIndex == 4 && shownBattery is { } battery) tray.SetBattery(battery.Percent, battery.Charging);
        else tray.SetIcon(IconFile());
    }

    private void OnControllersChanged()
    {
        var items = host.Controllers.Items;
        var lines = items.Select(i => $"{i.Number}: {i.ConnectionName} {i.Battery}%{(i.Charging ? ", " + Loc.Get("Ui.Charging") : "")}");
        if (items.Count == 0) lines = [Loc.Get("Ui.ReadingsHint")];
        tray.SetTooltip(string.Join("\n", lines.Prepend("DualGate")));

        (int, bool)? battery = items.MinBy(i => i.Battery) is { } lowest ? (lowest.Battery, lowest.Charging) : null;
        if (battery == shownBattery) return;
        shownBattery = battery;
        if (Settings.IconIndex == 4) UpdateTrayIcon();
    }

    private void ShowTrayMenu(int x, int y)
    {
        // Выходим из оконной процедуры значка, прежде чем активировать окно меню.
        dispatcher.TryEnqueue(() =>
        {
            if (exiting) return;
            trimmer.Cancel();
            trayMenu ??= new TrayMenu(onClosed: TrimIfHidden);
            trayMenu.Show(x, y, Theme, BuildTrayItems());
        });
    }

    // Меню трея тоже поднимает WinUI в память. При открытом окне убирать нечего.
    private void TrimIfHidden()
    {
        if (!exiting && window?.AppWindow.IsVisible != true) trimmer.Schedule();
    }

    private IEnumerable<MenuFlyoutItemBase> BuildTrayItems()
    {
        var controllers = host.Controllers.Items;
        foreach (var controller in controllers)
        {
            var menu = new MenuFlyoutSubItem
            {
                Text = $"{controller.Number}: {controller.Name} · {controller.ProfileName}",
                Icon = new FontIcon { Glyph = "\uE7FC" },
            };
            for (int i = 0; i < controller.Profiles.Count; i++)
            {
                int index = i;
                var profile = new ToggleMenuFlyoutItem { Text = controller.Profiles[i], IsChecked = i == controller.ProfileIndex };
                profile.Click += (_, _) => controller.ProfileIndex = index;
                menu.Items.Add(profile);
            }
            yield return menu;
        }

        var wireless = controllers.Where(c => c.CanDisconnect).ToList();
        if (wireless.Count > 0)
        {
            var disconnect = new MenuFlyoutSubItem { Text = Loc.Get("Ui.DisconnectMenu"), Icon = new FontIcon { Glyph = "\uE703" } };
            foreach (var controller in wireless)
            {
                var item = new MenuFlyoutItem { Text = $"{controller.Number}: {controller.Name} ({controller.Id})" };
                item.Click += (_, _) => controller.Disconnect();
                disconnect.Items.Add(item);
            }
            yield return disconnect;
        }
        if (controllers.Count > 0) yield return new MenuFlyoutSeparator();

        bool running = Host.Hub.running;
        yield return Item(running ? "StopText" : "StartText", running ? "\uE71A" : "\uE768",
            host.Busy ? null : () => _ = host.ToggleServiceAsync());
        yield return new MenuFlyoutSeparator();
        yield return Item("Ui.Open", "\uE8A7", ShowWindow);
        yield return Item("Ui.MinimizeToTray", "\uE921", window is null ? null : HideToTray);
        yield return Item("Ui.OpenProgramFolder", "\uE838", () => Shell.Open(Global.exedirpath));
        yield return new MenuFlyoutSeparator();
        yield return Item("Ui.Exit", "\uE711", ExitApp);
    }

    private static MenuFlyoutItem Item(string key, string glyph, Action action)
    {
        var item = new MenuFlyoutItem
        {
            Text = Loc.Get(key),
            Icon = new FontIcon { Glyph = glyph },
            IsEnabled = action is not null,
        };
        item.Click += (_, _) => action?.Invoke();
        return item;
    }

    public static void WriteCrashLog(string message, Exception ex)
    {
        try
        {
            Directory.CreateDirectory(UiState.Folder);
            File.AppendAllText(Path.Combine(UiState.Folder, "crash.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}\n{message}\n{ex}\n\n");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
