using System.ComponentModel;
using System.Diagnostics;
using DS4Windows;
using DualGate.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace DualGate.Pages;

/// <summary>Скачивание и установка и удаление драйверов.</summary>
public sealed partial class DriversPage : Page
{
    // Сменил ссылку — смени сумму и копию в extras.
    // 0.9.7.8 не брать: автор предупреждает о порче памяти и синем экране. В 0.9.8.1 открыта жалоба: HID-устройства не запускаются (#196), а синий экран #209 исправлен только после неё.
    private static readonly DriverPackage Usbip = new("https://github.com/vadimgrn/usbip-win2/releases/download/v.0.9.7.7/USBip-0.9.7.7-x64.exe",
        "51620fa5f9f8be5932bc9d786deee557ce06d5407a99cab490dcfac71f185fea");
    private static readonly DriverPackage ViGEm = new("https://github.com/nefarius/ViGEmBus/releases/download/v1.22.0/ViGEmBus_1.22.0_x64_x86_arm64.exe",
        "89220a7865076b342892f98865f3499fb7c4cfd673159e89d352c360fd014c6a");
    private static readonly DriverPackage HidHide = new("https://github.com/nefarius/HidHide/releases/download/v1.5.230.0/HidHide_1.5.230_x64.exe",
        "f4bbbcb82e6258641b887c74bc81c4c5f66e4aa811808dfc304347687b7605f6");
    private static readonly DriverPackage FakerInput64 = new("https://github.com/Ryochan7/FakerInput/releases/download/v0.1.1/FakerInput_Setup_0.1.1_x64.msi",
        "4c0aefb7340051a91d606776243298b5cd1143ef5508bbae6800c474f9ed0840");
    private static readonly DriverPackage FakerInput86 = new("https://github.com/Ryochan7/FakerInput/releases/download/v0.1.0/FakerInput_0.1.0_x86.msi",
        "0c0a01eef8c57c9b3db917131995a10adb3599cc643d2f27ad28d9511b96dec1");

    // Установка переживает уход с вкладки, а два установщика Windows сразу не запускает.
    private static Task installing;

    private readonly List<Button> buttons = [];
    private readonly List<Action> states = [];

    public DriversPage()
    {
        InitializeComponent();

        if (Environment.Is64BitOperatingSystem)
            AddDriver("usbip-win2", "USBip", Loc.Get("Ui.UsbipInfo"), Usbip, () => Drivers.Usbip);
        // «ViGEm Bus Driver» — имя в списке программ Windows.
        AddDriver("ViGEmBus", "ViGEm Bus", Loc.Get("Ui.ViGEmInfo"), ViGEm, Global.IsViGEmBusInstalled);
        if (Environment.Is64BitOperatingSystem)
            AddDriver("HidHide", "HidHide", Loc.Get("Ui.HidHideInfo"), HidHide, Global.IsHidHideInstalled);
        AddDriver("FakerInput", "FakerInput", Loc.Get("Ui.FakerInputInfo"), Environment.Is64BitOperatingSystem ? FakerInput64 : FakerInput86,
            Global.IsFakerInputInstalled);

        var bluetooth = new HyperlinkButton { Content = Loc.Get("Welcome.BluetoothSettings") };
        bluetooth.Click += (_, _) => Shell.Open("control.exe", "bthprops.cpl");
        Panel.Children.Add(bluetooth);
        ShowStates();
        // Страница перепроверяет драйверы: их могли поставить и без нас.
        Loaded += (_, _) =>
        {
            App.Current.Window?.LockPages();
            Host.Current.StateChanged += ShowChoice;
            ShowChoice();
        };
        Unloaded += (_, _) => Host.Current.StateChanged -= ShowChoice;
        if (installing is { IsCompleted: false }) _ = WaitAsync(installing);
    }

    private void ShowStates()
    {
        Drivers.Refresh();
        foreach (var show in states) show();
        Required.IsOpen = !Drivers.Ready;
        ShowChoice();
    }

    private void ShowChoice()
    {
        AutoDriver.Content = Loc.Format("Ui.DriverAuto", Drivers.Usbip || !Drivers.Vigem ? "usbip" : "ViGEmBus");
        VigemDriver.IsEnabled = Drivers.Vigem;
        UsbipDriver.IsEnabled = Drivers.Usbip;
        DriverBox.SelectedIndex = (int)UiState.Current.VirtualDriver;
        DriverBox.IsEnabled = !Host.Current.Busy;
        ToolTipService.SetToolTip(DriverBox, Loc.Format("Ui.DriverBoxTip", Drivers.UseUsbip ? "usbip" : "ViGEmBus"));
        AutomationProperties.SetName(DriverBox, Loc.Get("Ui.DriverBox"));
    }

    private async void OnDriverChanged(object sender, SelectionChangedEventArgs e)
    {
        var choice = (DriverChoice)DriverBox.SelectedIndex;
        if (choice == UiState.Current.VirtualDriver) return; // показали сохранённый выбор
        bool before = Drivers.UseUsbip;
        UiState.Current.VirtualDriver = choice;
        UiState.Current.Save();
        if (Drivers.UseUsbip != before) await Host.Current.RestartServiceAsync(); // геймпады пересоздаст другой драйвер
        ShowChoice();
    }

    private async Task WaitAsync(Task task)
    {
        foreach (var button in buttons) button.IsEnabled = false;
        await task;
        foreach (var button in buttons) button.IsEnabled = true;
        ShowStates();
    }

    /// <param name="product">Часть имени в списке программ Windows, по ней ищется удаление.</param>
    private void AddDriver(string name, string product, string info, DriverPackage package, Func<bool> isInstalled)
    {
        var status = new TextBlock { Style = (Style)Application.Current.Resources["SecondaryTextStyle"] };
        var button = new Button { MinWidth = 120, VerticalAlignment = VerticalAlignment.Center };
        var remove = new Button { Content = new FontIcon { Glyph = "\uE74D", FontSize = 14 }, Style = (Style)Application.Current.Resources["IconButtonStyle"], VerticalAlignment = VerticalAlignment.Center };
        ToolTipService.SetToolTip(remove, Loc.Get("Ui.Uninstall"));
        AutomationProperties.SetName(remove, Loc.Get("Ui.Uninstall"));
        void ShowState()
        {
            bool installed = isInstalled();
            status.Text = Loc.Get(installed ? "Ui.Installed" : "Ui.NotInstalled");
            button.Content = Loc.Get(installed ? "Ui.Reinstall" : "Ui.Install");
            remove.Visibility = installed ? Visibility.Visible : Visibility.Collapsed;
        }
        states.Add(ShowState);
        buttons.Add(button);
        buttons.Add(remove);

        async Task ChangeAsync(Func<Task<string>> change)
        {
            // Драйвер нельзя менять, пока служба держит виртуальные контроллеры.
            string problem = null;
            installing = Host.Current.WithServiceStoppedAsync(async () => problem = await change());
            await WaitAsync(installing);
            if (problem is not null) status.Text = problem;
        }
        button.Click += async (_, _) => await ChangeAsync(() => InstallAsync(package, text => status.Text = text));
        remove.Click += async (_, _) =>
        {
            if (Drivers.FindUninstaller(product) is not { } uninstaller)
            {
                await Dialogs.MessageAsync(this, Loc.Format("Ui.UninstallMissing", name), name);
                return;
            }
            if (!await Dialogs.ConfirmAsync(this, Loc.Format("Ui.UninstallText", name), name, Loc.Get("Ui.Uninstall"), Loc.Get("Cancel"))) return;
            await ChangeAsync(() => UninstallAsync(uninstaller.File, uninstaller.Arguments, text => status.Text = text));
        };

        var grid = new Grid { ColumnSpacing = 16 };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(new StackPanel
        {
            Spacing = 2,
            Children =
            {
                new TextBlock { Text = name, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] },
                new TextBlock { Text = info, TextWrapping = TextWrapping.Wrap },
                status,
            },
        });
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { button, remove } };
        Grid.SetColumn(actions, 1);
        grid.Children.Add(actions);
        Panel.Children.Add(new Border { Style = (Style)Application.Current.Resources["CardStyle"], Child = grid });
    }

    /// <summary>Возвращает текст ошибки или null.</summary>
    private static async Task<string> UninstallAsync(string file, string arguments, Action<string> report)
    {
        report(Loc.Get("Ui.Uninstalling"));
        try
        {
            using var process = Process.Start(new ProcessStartInfo(file, arguments) { UseShellExecute = true });
            await process.WaitForExitAsync();
            return null;
        }
        catch (Win32Exception ex)
        {
            return ex.Message;
        }
    }

    /// <summary>Возвращает текст ошибки или null.</summary>
    private static async Task<string> InstallAsync(DriverPackage package, Action<string> report)
    {
        try
        {
            await DriverInstaller.InstallAsync(package, report);
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or Win32Exception or OperationCanceledException
            or InvalidDataException or UnauthorizedAccessException)
        {
            return $"{Loc.Get("Resources:InstallFailed")} {ex.Message}";
        }
    }
}
