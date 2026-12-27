using DS4Windows;
using DualGate.Services;
using DualGate.Views;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace DualGate.Pages;

public sealed partial class SettingsPage : Page
{
    private readonly Dictionary<string, Action> tools;
    private readonly List<string> monitorIds = [""];

    public AppSettings S => AppSettings.Current;

    private bool Not(bool value) => !value;

    public SettingsPage()
    {
        InitializeComponent();
        // Самая тяжёлая страница: строим один раз, пока открыто окно.
        NavigationCacheMode = NavigationCacheMode.Enabled;

        string checker = Path.Combine(Global.exedirpath, "Tools", "XInputChecker", "XInputChecker.exe");
        string hidHide = Util.GetHidHideClientPath();
        tools = new Dictionary<string, Action>
        {
            [Loc.Get("ProfileFolder")] = () => Shell.Open(Path.Combine(Global.appdatapath, "Profiles")),
            [Loc.Get("ControlPanel")] = () => Shell.Open("control.exe", "joy.cpl"),
            [Loc.Get("CheckUpdateNow")] = () => _ = Updates.CheckNowAsync(this),
            [Loc.Get("Changelog")] = () => _ = Updates.ShowChangelogAsync(this),
        };
        if (File.Exists(checker)) tools[Loc.Get("XInputChecker")] = () => Shell.Open(checker);
        if (File.Exists(hidHide)) tools[Loc.Get("HidHideConfigClient")] = () => Shell.Open(hidHide);
        Tools.ItemsSource = tools.Keys.ToList();

        var languages = Loc.AvailableLanguages();
        LanguageBox.ItemsSource = languages;
        LanguageBox.SelectedIndex = Math.Max(0, languages.FindIndex(l => l.Name == Loc.Culture.Name));

        MonitorBox.Items.Add(Loc.Get("Ui.SystemMonitor"));
        foreach (var monitor in Global.GrabCurrentMonitors())
        {
            monitorIds.Add(monitor.DeviceID);
            MonitorBox.Items.Add(MonitorTitle(monitor.DeviceName));
        }
        MonitorBox.SelectedIndex = Math.Max(0, monitorIds.IndexOf(Global.AbsoluteDisplayEDID));
        MonitorBox.SelectionChanged += (_, _) =>
        {
            Global.AbsoluteDisplayEDID = monitorIds[Math.Max(0, MonitorBox.SelectedIndex)];
            Global.PrepareAbsMonitorBounds(Global.AbsoluteDisplayEDID);
            S.SaveSoon();
        };
    }

    // Имена у мониторов бывают одинаковые, поэтому отличаем их номером и разрешением.
    private static string MonitorTitle(string screen)
    {
        var size = Global.ScreenSize(screen, out bool primary);
        string title = $"{screen.Replace(@"\\.\DISPLAY", "")}: {size.Width}×{size.Height}";
        return primary ? $"{title}, {Loc.Get("Ui.PrimaryMonitor")}" : title;
    }

    private void OnLanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LanguageBox.SelectedItem is LanguageItem item && item.Name != Loc.Culture.Name)
            S.Language = item.Name;
    }

    private void OnToolClick(object sender, RoutedEventArgs e) => tools[(string)((Button)sender).Content]();

    private void OnDeviceOptionsClick(object sender, RoutedEventArgs e) => _ = App.Current.Window.ShowEditorAsync(new DeviceOptionsView());
}
