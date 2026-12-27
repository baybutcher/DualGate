using System.ComponentModel;
using DS4Windows;
using DualGate.Controls;
using DualGate.Models;
using DualGate.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DualGate.Pages;

public sealed partial class OutputSlotsPage : Page
{
    public List<OutputSlotItem> Slots { get; } =
        Host.Current.OutputSlots.SlotDeviceEntries.Select((entry, i) => new OutputSlotItem(entry, i + 1)).ToList();

    private OutputSlotItem Selected => List.SelectedItem as OutputSlotItem;

    public OutputSlotsPage()
    {
        InitializeComponent();
        AddGrips();
        foreach (var slot in Slots) slot.PropertyChanged += OnSlotChanged;
        Loaded += (_, _) =>
        {
            Host.Current.StateChanged += UpdateButtons;
            UpdateButtons();
        };
        Unloaded += (_, _) =>
        {
            Host.Current.StateChanged -= UpdateButtons;
            foreach (var slot in Slots) slot.Detach();
        };
    }

    // ---- Столбцы ----

    private static readonly double[] DefaultColumns = [40, 220, 220, 220, 90, 90];
    private const double MinColumn = 36;

    private readonly List<Grid> rows = [];

    // Ширины хранятся как доли: таблица всегда занимает окно целиком, сколько бы его ни растягивали.
    private double[] columns = UiState.Current.SlotColumns is { Length: 6 } saved && saved.All(w => w > 0) ? saved : DefaultColumns;

    private void AddGrips()
    {
        AddRow(HeaderRow);
        for (int i = 0; i < DefaultColumns.Length - 1; i++)
        {
            int column = i;
            var grip = new ColumnGrip();
            Grid.SetColumn(grip, column);
            HeaderRow.Children.Add(grip);
            grip.Dragged += shift => Resize(column, shift);
            grip.Released += () => SaveColumns(columns);
            grip.Reset += () =>
            {
                columns = DefaultColumns;
                ApplyColumns();
                SaveColumns(null);
            };
        }
    }

    private void OnRowLoaded(object sender, RoutedEventArgs e)
    {
        AddRow((Grid)sender);
        FitRows();
    }

    private void OnRowUnloaded(object sender, RoutedEventArgs e) => rows.Remove((Grid)sender);

    private void OnListResized(object sender, SizeChangedEventArgs e) => FitRows();

    // Все слоты видны сразу, без прокрутки, даже в самом маленьком окне.
    private void FitRows()
    {
        double height = Math.Clamp(Math.Floor(List.ActualHeight / Slots.Count), 28, 40);
        for (int i = 0; i < Slots.Count; i++)
            if (List.ContainerFromIndex(i) is ListViewItem row) row.Height = height;
    }

    private void AddRow(Grid row)
    {
        if (!rows.Contains(row)) rows.Add(row);
        while (row.ColumnDefinitions.Count < columns.Length) row.ColumnDefinitions.Add(new ColumnDefinition());
        ApplyColumns(row);
    }

    // Сколько прибавил один столбец, столько отдал соседний.
    private void Resize(int column, double shift)
    {
        var widths = HeaderRow.ColumnDefinitions.Select(c => c.ActualWidth).ToArray();
        shift = Math.Clamp(shift, Math.Min(0, MinColumn - widths[column]), Math.Max(0, widths[column + 1] - MinColumn));
        widths[column] += shift;
        widths[column + 1] -= shift;
        columns = widths;
        ApplyColumns();
        HeaderRow.UpdateLayout(); // следующий сдвиг считается уже от новых ширин
    }

    private void ApplyColumns() => rows.ForEach(ApplyColumns);

    private void ApplyColumns(Grid row)
    {
        for (int i = 0; i < columns.Length; i++) row.ColumnDefinitions[i].Width = new GridLength(columns[i], GridUnitType.Star);
    }

    private static void SaveColumns(double[] widths)
    {
        UiState.Current.SlotColumns = widths;
        UiState.Current.Save();
    }

    private void OnSlotChanged(object sender, PropertyChangedEventArgs e) => UpdateButtons();
    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    private void UpdateButtons()
    {
        bool running = Host.Hub.running;
        // Одна строка на оба случая: отдельная плашка отнимала бы высоту у таблицы.
        Hint.Text = Loc.Get(running ? "Ui.ReserveTip" : "Ui.SlotsNeedService");
        PlugButton.IsEnabled = running && Selected is { IsAttached: false };
        // Слот, занятый контроллером, освобождает сам контроллер.
        UnplugButton.IsEnabled = running && Selected is { IsAttached: true, IsActive: false };
        ReserveBox.IsEnabled = running && Selected is { IsAttached: true };
        ReserveBox.SelectedIndex = Selected is null ? -1 : Selected.IsPermanent ? 1 : 0;
    }

    private void OnReserveChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ReserveBox.SelectedIndex >= 0) Selected?.SetPermanent(ReserveBox.SelectedIndex == 1);
    }

    private void OnUnplug(object sender, RoutedEventArgs e) => Selected?.Unplug();

    private async void OnPlug(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } slot) return;
        if (slot.KnowsType)
        {
            slot.PlugKnown();
            return;
        }

        OutContType[] types = [.. OutContTypeExtensions.All.Where(t => !t.NeedsUsbip() || Drivers.Usbip)];
        var type = new SteadyComboBox
        {
            Header = Loc.Get("Ui.DeviceType"),
            ItemsSource = types.Select(Names.Of).ToList(),
            SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        var reserve = new SteadyComboBox
        {
            Header = Loc.Get("Ui.ReserveType"),
            Items = { Loc.Get("Dynamic"), Loc.Get("Permanent") },
            SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        var dialog = new ContentDialog
        {
            Title = Loc.Get("Plug"),
            Content = new StackPanel { Spacing = 12, MinWidth = 280, Children = { type, reserve } },
            PrimaryButtonText = Loc.Get("Accept"),
            CloseButtonText = Loc.Get("Cancel"),
            DefaultButton = ContentDialogButton.Primary,
        };
        if (await Dialogs.ShowAsync(this, dialog) == ContentDialogResult.Primary)
            slot.Plug(types[type.SelectedIndex], reserve.SelectedIndex == 1);
    }
}
