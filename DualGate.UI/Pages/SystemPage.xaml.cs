using DualGate.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DualGate.Pages;

/// <summary>Строка списка: готовые тексты для карточки.</summary>
public sealed class SystemGamepadRow(SystemGamepad gamepad)
{
    public string Name => gamepad.Name;

    public string Status => Loc.Get(gamepad.Hidden switch
    {
        true => "Ui.GamepadHidden",
        false => "Ui.GamepadSeen",
        null => "Ui.GamepadUnknown",
    });

    public string StatusGlyph => gamepad.Hidden switch { true => "\uED1A", false => "\uE890", null => "\uE897" };
}

/// <summary>Все геймпады, какие есть в Windows: настоящие и виртуальные, с отметкой, что скрыто в HidHide.</summary>
public sealed partial class SystemPage : Page
{
    private readonly UiTimer timer;
    private List<string> shown;
    private bool reading;

    public SystemPage()
    {
        InitializeComponent();
        timer = new UiTimer(TimeSpan.FromSeconds(2), () => _ = ReadAsync(always: false));
        Loaded += (_, _) =>
        {
            Host.Current.ControllersChanged += OnControllersChanged;
            _ = ReadAsync(always: true);
            timer.Start();
        };
        Unloaded += (_, _) =>
        {
            Host.Current.ControllersChanged -= OnControllersChanged;
            timer.Stop();
        };
    }

    private int used = -1;

    // Событие приходит и при смене заряда: перечитываем, только если изменилось число контроллеров.
    private void OnControllersChanged()
    {
        if (used == Host.Current.Controllers.Items.Count) return;
        _ = ReadAsync(always: true);
    }

    private void OnRefresh(object sender, RoutedEventArgs e) => _ = ReadAsync(always: true);

    /// <param name="always">false — только если набор устройств изменился. HidHide зря не открываем: он пускает по одному.</param>
    private async Task ReadAsync(bool always)
    {
        if (reading) return;
        reading = true;
        try
        {
            int count = Host.Current.Controllers.Items.Count;
            var ids = await Task.Run(SystemGamepads.Ids);
            if (!always && shown is not null && shown.SequenceEqual(ids)) return;
            var gamepads = await Task.Run(SystemGamepads.Read);
            (shown, used) = (ids, count);
            List.ItemsSource = gamepads.Select(g => new SystemGamepadRow(g)).ToList();
            EmptyText.Visibility = gamepads.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        finally
        {
            reading = false;
        }
    }
}
