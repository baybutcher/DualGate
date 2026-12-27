using System.Collections.ObjectModel;
using DS4Windows;
using DualGate.Models;
using DualGate.Services;
using DS4WinWPF;
using DS4WinWPF.DS4Forms.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace DualGate.Pages;

public sealed partial class AutoProfilesPage : Page
{
    private static AutoProfilesViewModel Model => Host.Current.AutoProfiles;

    private readonly List<string> choices;

    public AppSettings S => AppSettings.Current;

    private static ObservableCollection<AutoProfileEntity> Rules => Host.Current.AutoRules;

    private AutoProfileItem Selected => List.SelectedItem as AutoProfileItem;

    public AutoProfilesPage()
    {
        choices = [Loc.Get("None"), .. Host.Current.Controllers.ProfileNames];
        InitializeComponent();
        Refresh();
    }

    // ---- Список ----

    /// <summary>Сначала сохранённые в порядке проверки (его можно менять), затем найденные поиском.</summary>
    private void Refresh(ProgramItem select = null)
    {
        var items = Model.ProgramColl.OrderBy(p => p.Exists ? Rules.IndexOf(p.MatchedAutoProfile) : int.MaxValue)
            .Select(p => new AutoProfileItem(p)).OrderBy(i => i.IsSaved ? 0 : 1)
            .ThenBy(i => i.IsSaved ? "" : i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        List.ItemsSource = items;
        List.SelectedItem = items.Find(i => i.Program == select);
        EmptyText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowProgram(Selected);
    }

    private void OnAddSteam(object sender, RoutedEventArgs e) => _ = SearchAsync(f => f.AddSteam());
    private void OnAddStartMenu(object sender, RoutedEventArgs e) =>
        _ = SearchAsync(f => f.AddStartMenu(link => (Model.ResolveMsiShortcut(link) ?? Model.ResolveShortcut(link), Model.ResolveShortcutAndArgument(link))));

    private async void OnAddFolder(object sender, RoutedEventArgs e)
    {
        if (await Dialogs.OpenFolderAsync(this) is { } folder) await SearchAsync(f => f.AddFolder(folder));
    }

    private async void OnAddFile(object sender, RoutedEventArgs e)
    {
        if (await Dialogs.OpenFileAsync(this, ".exe") is not { } file) return;
        var program = Find(file) ?? ProgramFinder.Item(file);
        if (program is null) return;
        if (!Model.ProgramColl.Contains(program)) Model.ProgramColl.Add(program);
        Refresh(program);
    }

    private static ProgramItem Find(string path) =>
        Model.ProgramColl.FirstOrDefault(p => p.Path.Equals(path, StringComparison.OrdinalIgnoreCase));

    /// <summary>Ищет программы в фоне и предлагает отметить нужные: в список попадают только они.</summary>
    private async Task SearchAsync(Action<ProgramFinder> search)
    {
        Searching.IsActive = true;
        EmptyText.Visibility = Visibility.Collapsed;
        AddButton.IsEnabled = HideButton.IsEnabled = List.IsEnabled = false;

        var finder = new ProgramFinder();
        var known = Model.ProgramColl.Select(p => p.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var found = await Task.Run(() =>
        {
            search(finder);
            return finder.Files.Where(f => !known.Contains(f)).Select(ProgramFinder.Item).Where(p => p is not null)
                .OrderBy(p => finder.Names.GetValueOrDefault(p.Path, p.Filename), StringComparer.CurrentCultureIgnoreCase).ToList();
        });

        Searching.IsActive = false;
        AddButton.IsEnabled = HideButton.IsEnabled = List.IsEnabled = true;
        var chosen = await ChooseAsync(found, finder);
        foreach (var program in chosen) Model.ProgramColl.Add(program);
        Refresh(chosen.FirstOrDefault());
    }

    private async Task<List<ProgramItem>> ChooseAsync(List<ProgramItem> found, ProgramFinder finder)
    {
        string denied = finder.Denied.Count == 0 ? null
            : Loc.Format("Ui.FindDenied", string.Join("\n", finder.Denied.Take(3)) + (finder.Denied.Count > 3 ? "\n…" : ""));
        if (found.Count == 0)
        {
            await Dialogs.MessageAsync(this, denied ?? Loc.Get("Ui.FindNothing"), Loc.Get("AddPrograms"));
            return [];
        }

        // Диалог выше окна не бывает и лишнее обрезает, поэтому список занимает то, что осталось от остального.
        double free = Math.Min(XamlRoot.Size.Height, 756) - 260;
        if (denied is not null)
        {
            var measure = new TextBlock { Text = denied, TextWrapping = TextWrapping.Wrap };
            measure.Measure(new Windows.Foundation.Size(380, double.PositiveInfinity));
            free -= measure.DesiredSize.Height + 50;
        }
        var items = found.Select(p => new AutoProfileItem(p, finder.Names.GetValueOrDefault(p.Path))).ToList();
        var list = new ListView
        {
            SelectionMode = ListViewSelectionMode.Multiple,
            ItemTemplate = List.ItemTemplate,
            ItemContainerStyle = List.ItemContainerStyle,
            ItemsSource = items,
            Width = 460,
            Height = Math.Clamp(free, 110, items.Count * 58 + 8),
        };
        list.SelectAll();
        var content = new StackPanel { Spacing = 12, Children = { new TextBlock { Text = Loc.Get("Ui.FindChoose"), TextWrapping = TextWrapping.Wrap }, list } };
        if (denied is not null)
            content.Children.Add(new InfoBar { IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Warning, Message = denied, MaxWidth = 460 });

        var dialog = new ContentDialog
        {
            Title = Loc.Get("AddPrograms"),
            Content = content,
            PrimaryButtonText = Loc.Get("Ui.FindAdd"),
            CloseButtonText = Loc.Get("Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = list.SelectedItems.Count > 0,
        };
        list.SelectionChanged += (_, _) => dialog.IsPrimaryButtonEnabled = list.SelectedItems.Count > 0;
        if (await Dialogs.ShowAsync(this, dialog) != ContentDialogResult.Primary) return [];
        var chosen = list.SelectedItems.Cast<AutoProfileItem>().ToList();
        foreach (var item in chosen) UiState.Current.ProgramNames[item.Path] = item.Name;
        UiState.Current.Save();
        return [.. chosen.Select(i => i.Program)];
    }

    private void OnHideUnchecked(object sender, RoutedEventArgs e)
    {
        Model.RemoveUnchecked();
        Refresh();
    }

    // Меню относится к строке под указателем, а не к выбранной раньше. С клавиатуры — к выбранной.
    private void OnMenu(UIElement sender, ContextRequestedEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is AutoProfileItem pointed) List.SelectedItem = pointed;
        else if ((e.OriginalSource as ListViewItem)?.Content is AutoProfileItem focused) List.SelectedItem = focused;
        if (Selected is not { } item) return;
        e.Handled = true;
        ShowMenu(item, e.TryGetPosition(List, out var point) ? point : null);
    }

    private void ShowMenu(AutoProfileItem item, Windows.Foundation.Point? point)
    {
        var menu = new MenuFlyout();
        void Entry(string key, string glyph, Action click, bool enabled = true)
        {
            var entry = new MenuFlyoutItem { Text = Loc.Get(key), Icon = new FontIcon { Glyph = glyph }, IsEnabled = enabled };
            entry.Click += (_, _) => click();
            menu.Items.Add(entry);
        }

        if (item.IsSaved)
        {
            // Порядок есть только у сохранённых правил: срабатывает первое подходящее.
            int index = Rules.IndexOf(item.Program.MatchedAutoProfile);
            Entry("MoveUp", "\uE70E", () => Move(item, -1), index > 0);
            Entry("MoveDown", "\uE70D", () => Move(item, 1), index < Rules.Count - 1);
            menu.Items.Add(new MenuFlyoutSeparator());
            Entry("Remove", "\uE74D", () => Remove(item));
        }
        else
        {
            Entry("Ui.HideFromList", "\uED1A", () => Hide(item));
        }

        if (point is { } at) menu.ShowAt(List, at);
        else menu.ShowAt((FrameworkElement)List.ContainerFromItem(item) ?? List);
    }

    private void Move(AutoProfileItem item, int direction)
    {
        int index = Rules.IndexOf(item.Program.MatchedAutoProfile);
        Rules.Move(index, index + direction);
        Host.Current.SaveAutoProfiles();
        Refresh(item.Program);
    }

    private void Hide(AutoProfileItem item)
    {
        Model.ProgramColl.Remove(item.Program);
        Refresh();
    }

    // ---- Редактор ----

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) => ShowProgram(Selected);

    private void ShowProgram(AutoProfileItem item)
    {
        Editor.IsEnabled = item is not null;
        RemoveButton.IsEnabled = item?.IsSaved == true;
        EditorTitle.Text = item?.Name ?? Loc.Get("Ui.SelectProgram");
        PathBox.Text = item?.Program.Path ?? "";
        TitleBox.Text = item?.Program.Title ?? "";
        TurnOffBox.IsChecked = item?.Program.Turnoff ?? false;
        Slots.ItemsSource = Enumerable.Range(0, ControlService.CURRENT_DS4_CONTROLLER_LIMIT).Select(i => new AutoProfileSlot
        {
            Label = Loc.Get($"Controller{i + 1}Text"),
            Choices = choices,
            Index = item?.ProfileOf(i) is { } name ? Math.Max(0, choices.IndexOf(name)) : 0,
        }).ToList();
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } item) return;
        var program = item.Program;
        string path = PathBox.Text.Trim(), title = TitleBox.Text.Trim();
        if (path.Length == 0 && title.Length == 0) return; // такое правило сработало бы для любого окна

        program.Path = path;
        program.Title = title;
        program.Turnoff = TurnOffBox.IsChecked == true;
        var slots = (List<AutoProfileSlot>)Slots.ItemsSource;
        for (int i = 0; i < slots.Count; i++) item.SetProfileIndex(i, Math.Max(0, slots[i].Index));

        if (program.MatchedAutoProfile is null) Model.CreateAutoProfileEntry(program);
        else Model.PersistAutoProfileEntry(program);
        HideFromProgram(program, program.Turnoff);
        Host.Current.SaveAutoProfiles();
        Refresh(program);
    }

    private void OnRemove(object sender, RoutedEventArgs e)
    {
        if (Selected is { IsSaved: true } item) Remove(item);
    }

    private void Remove(AutoProfileItem item)
    {
        HideFromProgram(item.Program, false);
        Model.RemoveAutoProfileEntry(item.Program);
        Host.Current.SaveAutoProfiles();
        Refresh();
    }

    // Ядро смотрит на последние четыре символа пути и на коротком пути упало бы.
    private static void HideFromProgram(ProgramItem program, bool add)
    {
        if (program.Path.Length >= 4) Model.AddExeToHIDHideWhenSaving(program, add);
    }
}
