using System.Collections.Specialized;
using DualGate.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace DualGate.Pages;

public sealed partial class LogPage : Page
{
    public LogPage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            Log.Items.CollectionChanged += OnLogChanged;
            UpdateEmptyText();
        };
        Unloaded += (_, _) => Log.Items.CollectionChanged -= OnLogChanged;
    }

    private void OnLogChanged(object sender, NotifyCollectionChangedEventArgs e) => UpdateEmptyText();

    private void UpdateEmptyText() =>
        EmptyText.Visibility = Log.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    private void OnClearClick(object sender, RoutedEventArgs e) => Log.Items.Clear();

    // Длинное сообщение удобнее читать и копировать в отдельном окне.
    private void OnDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (((ListView)sender).SelectedItem is LogEntry entry) _ = Dialogs.MessageAsync(this, entry.Message, entry.TimeText);
    }

    private async void OnExportClick(object sender, RoutedEventArgs e)
    {
        string path = await Dialogs.SaveFileAsync(this, $"dualgate_log_{DateTime.Now:yyyy-MM-dd_HH-mm}", "Text", ".txt");
        if (path is null) return;

        try
        {
            await File.WriteAllLinesAsync(path, Log.Items.Select(i => i.ToString()).ToList());
            Log.Add(Loc.Format("Ui.LogExported", path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Add($"{path}: {ex.Message}", warning: true);
        }
    }
}
