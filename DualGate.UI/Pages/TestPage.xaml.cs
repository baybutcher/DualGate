using System.Runtime.InteropServices;
using DualGate.Models;
using DualGate.Services;
using DualGate.Views;
using DS4Windows;
using DS4Windows.InputDevices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace DualGate.Pages;

/// <summary>Проверка контроллера: кнопки и стики, дрифт, вибрация, курки, тачпад, гироскоп.</summary>
public sealed partial class TestPage : Page
{
    private readonly Func<ITestTab>[] create = [() => new ButtonsTest(), () => new DriftTest(), () => new RumbleTest(), () => new HapticsTest(), () => new TouchTest(), () => new GyroTest()];
    private readonly ITestTab[] tabs = new ITestTab[6];
    private readonly TestFrame frame = new();
    private readonly UiTimer timer;
    private ITestTab current;

    public TestPage()
    {
        InitializeComponent();
        NavigationCacheMode = NavigationCacheMode.Enabled; // строим один раз, пока открыто окно
        Tabs.SelectedItem = Tabs.Items[0];
        timer = new UiTimer(TimeSpan.FromMilliseconds(1000 / 60.0), Update);
        Loaded += (_, _) =>
        {
            Host.Current.ControllersChanged += ListDevices;
            ListDevices();
            Update(); // до первого кадра: иначе мелькнёт надпись «не подключён»
            timer.Start();
        };
        Unloaded += (_, _) =>
        {
            Host.Current.ControllersChanged -= ListDevices;
            timer.Stop();
            ControlService.BlockPSButton = false;
            current?.Stop();
        };
    }

    private void ListDevices()
    {
        var names = Host.Current.Controllers.Items.Select(i => $"{i.Number}. {i.Name}").ToList();
        if (DeviceBox.ItemsSource is List<string> shown && shown.SequenceEqual(names)) return;
        int selected = Math.Clamp(DeviceBox.SelectedIndex, 0, Math.Max(0, names.Count - 1));
        DeviceBox.ItemsSource = names;
        DeviceBox.SelectedIndex = names.Count == 0 ? -1 : selected;
        DeviceBox.Visibility = names.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnTabChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        current?.Stop();
        int index = Math.Max(0, sender.Items.IndexOf(sender.SelectedItem));
        current = tabs[index] ??= create[index]();
        Body.Children.Clear();
        Body.Children.Add((UIElement)current);
        ActionHost.Content = current.Action;
    }

    /// <summary>Наше ли окно сейчас активно: в фоне контроллер должен работать как обычно.</summary>
    private static bool IsActive()
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out uint process);
        return process == Environment.ProcessId;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

    private void Update()
    {
        // Кнопка PS у виртуального Xbox переключает окна Windows, и тест ушёл бы на задний план.
        ControlService.BlockPSButton = current is ButtonsTest && IsActive();
        var items = Host.Current.Controllers.Items;
        int index = DeviceBox.SelectedIndex;
        ControllerItem item = index >= 0 && index < items.Count ? items[index] : null;
        EmptyState.Visibility = item is null ? Visibility.Visible : Visibility.Collapsed;
        Body.Visibility = ActionHost.Visibility = item is null ? Visibility.Collapsed : Visibility.Visible;
        if (frame.Device != item?.Device)
        {
            current.Stop();
            frame.Device = item?.Device;
            ShowTabs();
        }
        if (item is null) return;
        frame.Slot = item.Index;
        // Кадр мог не успеть скопироваться — тогда остаются прежние значения.
        if (Read()) current.Show(frame);
    }

    /// <summary>У Xbox нет сопротивления курков, тачпада и гироскопа.</summary>
    private void ShowTabs()
    {
        bool full = frame.Device is not XboxDevice;
        if (!full && Tabs.Items.IndexOf(Tabs.SelectedItem) >= 3) Tabs.SelectedItem = Tabs.Items[0];
        foreach (var tab in Tabs.Items.Skip(3)) tab.Visibility = full ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Снимает копию состояния, пока поток чтения ждёт контроллер. Занят — берём следующий кадр: поток окна не ждёт.</summary>
    private bool Read()
    {
        if (!frame.Device.ReadWaitEv.IsSet) return false;
        frame.Device.ReadWaitEv.Reset();
        try
        {
            Host.Hub.getDS4State(frame.Slot).CopyTo(frame.Raw);
            Host.Hub.getDS4StateTemp(frame.Slot).CopyTo(frame.Output);
        }
        finally
        {
            frame.Device.ReadWaitEv.Set();
        }
        return true;
    }
}
