using System.Collections.Specialized;
using DS4Windows;
using DualGate.Controls;
using DualGate.Services;
using DS4WinWPF.DS4Forms.ViewModels;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using StepOutput = DS4Windows.MacroStep.StepOutput;
using StepType = DS4Windows.MacroStep.StepType;

namespace DualGate.Views;

/// <summary>Запись и правка макроса. При сохранении макрос записывается в переданные настройки кнопки.</summary>
public sealed partial class MacroView : EditorView
{
    // Коды шагов ядра: см. MacroParser.
    private const int RumbleBase = 1_000_000, LightbarBase = 1_000_000_000;
    private const int FourthMouse = 259, FifthMouse = 260;

    private readonly RecordBoxViewModel model;
    private readonly int device;
    private readonly DispatcherTimer padTimer = new() { Interval = TimeSpan.FromMilliseconds(10) };

    private readonly ListView list = new() { SelectionMode = ListViewSelectionMode.Single };
    private readonly TextBlock empty = new() { Text = Loc.Get("Ui.MacroEmpty"), Margin = new Thickness(12) };
    private readonly Button record, play, save, cancel, edit, delete;
    private readonly StackPanel recordPanel = new() { Spacing = 8, Visibility = Visibility.Collapsed };
    private readonly StackPanel options = new() { Spacing = 8 };
    private readonly StackPanel sensitive = new() { Spacing = 8 };
    private readonly Border recordArea;
    private Button rumble, lightbar;
    private CancellationTokenSource playing; // не null — макрос проигрывается или идёт отсчёт

    /// <param name="full">false — без режима повтора и скан-кодов: для кнопок «Мультидействия».</param>
    public MacroView(int device, DS4ControlSettings settings, bool shift, bool full = true)
    {
        this.device = device;
        model = new RecordBoxViewModel(device, settings, shift, full);
        padTimer.Tick += (_, _) => model.ProcessDS4Tick();

        save = SaveButton();
        cancel = CancelButton();
        record = Button("Ui.Record", ToggleRecording, accent: true);
        play = Button("Ui.MacroPlay", TogglePlaying);
        edit = Button("Ui.EditStep", EditSelected);
        delete = Button("Ui.DeleteStep", DeleteSelected);

        recordArea = new Border
        {
            Style = (Style)Application.Current.Resources["CardStyle"],
            Height = 120,
            Child = new TextBlock
            {
                Text = Loc.Get("Ui.RecordHint"),
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
            },
        };
        recordArea.PointerPressed += OnPointer;
        recordArea.PointerReleased += OnPointer;

        BuildOptions(full);
        foreach (var item in model.MacroSteps) list.Items.Add(Row(item));
        model.MacroSteps.CollectionChanged += OnStepsChanged;
        list.SelectionChanged += (_, _) => UpdateButtons();
        list.DoubleTapped += (_, _) => EditSelected();
        list.ContextRequested += OnContextRequested;
        list.ItemContainerTransitions = []; // иначе первый шаг проявляется с опозданием, пока остальные уже видны

        IsTabStop = true; // чтобы фокус во время записи был у самого редактора, а не у кнопки «Остановить»
        PreviewKeyDown += OnKeyDown;
        PreviewKeyUp += OnKeyUp;

        Content = Narrow(Layout(Header(Title(Loc.Get("Ui.Macro")), cancel, save), BuildBody()));
        UpdateButtons();
    }

    // ---- Разметка ----

    private Grid BuildBody()
    {
        var grid = new Grid { Padding = new Thickness(20, 0, 20, 20), ColumnSpacing = 20 };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(SideWidth) });
        grid.Children.Add(new Border
        {
            Style = (Style)Application.Current.Resources["CardStyle"],
            Padding = new Thickness(4),
            Child = new Grid { Children = { empty, list } },
        });
        // Запуск и запись всегда внизу на одном месте: остальные кнопки на время записи меняются.
        record.HorizontalAlignment = play.HorizontalAlignment = HorizontalAlignment.Stretch;
        var bottom = new StackPanel { Spacing = 8, Children = { play, record } };
        Grid.SetRow(bottom, 1);
        var side = new Grid { RowSpacing = 12, Children = { new ScrollViewer { Content = options }, bottom } };
        side.RowDefinitions.Add(new RowDefinition());
        side.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetColumn(side, 1);
        grid.Children.Add(side);
        return grid;
    }

    private void BuildOptions(bool full)
    {
        recordPanel.Children.Add(recordArea);
        Toggle("RecordBox.FourthMB", () => MouseToggle(FourthMouse));
        Toggle("RecordBox.FifthMB", () => MouseToggle(FifthMouse));
        rumble = Toggle("RecordBox.AddRumble", ToggleRumble);
        lightbar = Toggle("RecordBox.ChangeLightbarColor", ToggleLightbar);
        options.Children.Add(recordPanel);

        var form = new Form(model);
        form.Group();
        form.Toggle("RecordBox.RecordDelays", nameof(model.RecordDelays));
        if (full)
        {
            form.Toggle("ScanCode", nameof(model.UseScanCode), tip: Loc.Get("Resources:MacroScanCodeTip"));
            form.Choice("RecordBox.MacroOrder", nameof(model.MacroModeIndex), [Loc.Get("RecordBox.PlayOnce"), Loc.Get("RecordBox.RepeatWhileHeld")]);
        }
        sensitive.Children.Add(form.Root);

        sensitive.Children.Add(Pair(edit, delete));
        sensitive.Children.Add(Pair(Button("RecordBox.InsertWait", InsertWait), Button("Clear", model.MacroSteps.Clear)));

        var load = new DropDownButton { Content = Loc.Get("RecordBox.LoadPreset") };
        var menu = new MenuFlyout();
        menu.Items.Add(MenuItem("Ui.CyclePrograms", () =>
        {
            model.MacroSteps.Clear();
            model.WriteCycleProgramsPreset();
        }));
        menu.Items.Add(MenuItem("Ui.FromFile", () => _ = LoadPresetAsync()));
        load.Flyout = menu;
        sensitive.Children.Add(Pair(load, Button("RecordBox.SavePreset", () => _ = SavePresetAsync())));
        options.Children.Add(sensitive);
        options.Children.Add(new TextBlock
        {
            Text = Loc.Get("RecordBox.UseActionToRecord"),
            TextWrapping = TextWrapping.Wrap,
            Style = (Style)Application.Current.Resources["SecondaryTextStyle"],
        });
    }

    private Button Toggle(string key, Action click)
    {
        var button = Button(key, click);
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.IsTabStop = false;
        button.AllowFocusOnInteraction = false;
        recordPanel.Children.Add(button);
        return button;
    }

    private static Grid Pair(FrameworkElement first, FrameworkElement second)
    {
        var grid = new Grid { ColumnSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        first.HorizontalAlignment = second.HorizontalAlignment = HorizontalAlignment.Stretch;
        Grid.SetColumn(second, 1);
        grid.Children.Add(first);
        grid.Children.Add(second);
        return grid;
    }

    private static MenuFlyoutItem MenuItem(string key, Action click)
    {
        var item = new MenuFlyoutItem { Text = Loc.Get(key) };
        item.Click += (_, _) => click();
        return item;
    }

    private static StackPanel Row(MacroStepItem item) => new()
    {
        Orientation = Orientation.Horizontal,
        Spacing = 12,
        Children =
        {
            new FontIcon { Glyph = item.Step.ActType switch { StepType.ActDown => "\uE74B", StepType.ActUp => "\uE74A", _ => "\uE916" }, FontSize = 14 },
            new TextBlock { Text = Describe(item.Step) },
        },
    };

    private static string Describe(MacroStep step)
    {
        int value = step.Value;
        return step.OutputType switch
        {
            _ when step.ActType == StepType.Wait => Loc.Format("Ui.WaitStep", value - MacroStep.WAIT_OFFSET),
            StepOutput.Rumble when value == RumbleBase => Loc.Get("Ui.StopRumble"),
            StepOutput.Rumble => $"{Loc.Get("Rumble")}: {Loc.Get("Heavy").ToLower()} {ToPercent((value - RumbleBase) / 1000)}%, {Loc.Get("Ui.RumbleLight").ToLower()} {ToPercent((value - RumbleBase) % 1000)}%",
            StepOutput.Lightbar when value == LightbarBase => Loc.Get("Ui.ResetLightbar"),
            StepOutput.Lightbar => $"{Loc.Get("Ui.LightbarColor")}: {(value - LightbarBase) / 1_000_000}, {(value - LightbarBase) / 1000 % 1000}, {(value - LightbarBase) % 1000}",
            StepOutput.Key => Names.OfKey(value),
            _ => step.Name ?? value.ToString(),
        };
    }

    private static int ToPercent(int strength) => (int)Math.Round(strength / 2.55);

    private void OnStepsChanged(object sender, NotifyCollectionChangedEventArgs e)
    {
        switch (e.Action)
        {
            case NotifyCollectionChangedAction.Add:
                for (int i = 0; i < e.NewItems.Count; i++) list.Items.Insert(e.NewStartingIndex + i, Row((MacroStepItem)e.NewItems[i]));
                list.ScrollIntoView(list.Items[e.NewStartingIndex]);
                break;
            case NotifyCollectionChangedAction.Remove:
                list.Items.RemoveAt(e.OldStartingIndex);
                break;
            default:
                list.Items.Clear();
                foreach (var item in model.MacroSteps) list.Items.Add(Row(item));
                break;
        }
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        int index = list.SelectedIndex;
        bool selected = index >= 0 && index < model.MacroSteps.Count;
        empty.Visibility = model.MacroSteps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        delete.IsEnabled = selected;
        edit.IsEnabled = selected && IsEditable(model.MacroSteps[index].Step);
        play.IsEnabled = playing is not null || model.MacroSteps.Count > 0;
        record.IsEnabled = playing is null;
        if (!model.Recording && playing is null)
            record.Content = selected ? Loc.Format("Ui.RecordBefore", Describe(model.MacroSteps[index].Step)) : Loc.Get("Ui.Record");
    }

    // ---- Запись ----

    private void ToggleRecording()
    {
        if (model.Recording) StopRecording();
        else StartRecording();
    }

    private void StartRecording()
    {
        model.Recording = true;
        InputLock.Take();
        model.AppendIndex = list.SelectedIndex;
        record.Content = Loc.Get("Ui.RecordStop");
        SetControls(recording: true);
        model.Sw.Restart();
        padTimer.Start();
        Focus(FocusState.Programmatic);
    }

    private void StopRecording()
    {
        if (!model.Recording) return;
        // Незакрытые нажатия закрываем: иначе макрос оставит кнопку зажатой.
        if (model.KeysdownMap.ContainsKey(FourthMouse)) MouseToggle(FourthMouse);
        if (model.KeysdownMap.ContainsKey(FifthMouse)) MouseToggle(FifthMouse);
        if (model.ToggleLightbar) ToggleLightbar();
        if (model.ToggleRumble) ToggleRumble();

        model.Recording = false;
        InputLock.Release();
        padTimer.Stop();
        model.Sw.Stop();
        model.AppendIndex = -1;
        model.KeysdownMap.Clear();
        SetControls(recording: false);
        list.SelectedIndex = -1;
        UpdateButtons();
    }

    private void SetControls(bool recording)
    {
        recordPanel.Visibility = recording ? Visibility.Visible : Visibility.Collapsed;
        sensitive.Visibility = recording ? Visibility.Collapsed : Visibility.Visible;
        play.Visibility = recording ? Visibility.Collapsed : Visibility.Visible;
        list.IsHitTestVisible = !recording;
        save.IsEnabled = cancel.IsEnabled = !recording;
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (playing is { } run && started == run)
        {
            e.Handled = true; // свои же нажатия: иначе Esc или Enter из макроса нажали бы кнопки редактора
            return;
        }
        if (!model.Recording)
        {
            if (e.Key == VirtualKey.Delete && list.SelectedIndex >= 0 && e.OriginalSource is not TextBox)
            {
                DeleteSelected();
                e.Handled = true;
            }
            return;
        }

        e.Handled = true;
        int key = KeyInput.Code(e);
        if (key != 0 && model.KeysdownMap.TryAdd(key, true)) AddKey(key, StepType.ActDown);
    }

    private void OnKeyUp(object sender, KeyRoutedEventArgs e)
    {
        e.Handled |= started is not null;
        if (!model.Recording) return;
        e.Handled = true;
        int key = KeyInput.Code(e);
        if (key == 0) return;
        if (model.KeysdownMap.Remove(key))
        {
            AddKey(key, StepType.ActUp);
        }
        else if (RecordBoxViewModel.KeydownOverrides.Contains(key))
        {
            // Print Screen присылает только отпускание.
            AddKey(key, StepType.ActDown, ignoreDelay: true);
            AddKey(key, StepType.ActUp, ignoreDelay: true);
        }
    }

    private void AddKey(int key, StepType type, bool ignoreDelay = false) =>
        model.AddMacroStep(new MacroStep(key, Names.OfKey(key), type, StepOutput.Key), ignoreDelay);

    private void OnPointer(object sender, PointerRoutedEventArgs e)
    {
        if (!model.Recording) return;
        var (value, down) = e.GetCurrentPoint(recordArea).Properties.PointerUpdateKind switch
        {
            PointerUpdateKind.LeftButtonPressed => (256, true),
            PointerUpdateKind.LeftButtonReleased => (256, false),
            PointerUpdateKind.RightButtonPressed => (257, true),
            PointerUpdateKind.RightButtonReleased => (257, false),
            PointerUpdateKind.MiddleButtonPressed => (258, true),
            PointerUpdateKind.MiddleButtonReleased => (258, false),
            PointerUpdateKind.XButton1Pressed => (FourthMouse, true),
            PointerUpdateKind.XButton1Released => (FourthMouse, false),
            PointerUpdateKind.XButton2Pressed => (FifthMouse, true),
            PointerUpdateKind.XButton2Released => (FifthMouse, false),
            _ => (0, false),
        };
        if (value == 0) return;
        if (down) recordArea.CapturePointer(e.Pointer); // чтобы не потерять отпускание за краем области
        if (down ? model.KeysdownMap.TryAdd(value, true) : model.KeysdownMap.Remove(value))
            AddButton(value, down ? StepType.ActDown : StepType.ActUp);
        e.Handled = true;
        Focus(FocusState.Programmatic);
    }

    private void AddButton(int value, StepType type) =>
        model.AddMacroStep(new MacroStep(value, MacroParser.macroInputNames[value], type, StepOutput.Button));

    private void MouseToggle(int value)
    {
        if (model.KeysdownMap.Remove(value))
        {
            AddButton(value, StepType.ActUp);
        }
        else
        {
            model.KeysdownMap.Add(value, true);
            AddButton(value, StepType.ActDown);
        }
    }

    private void ToggleRumble()
    {
        bool on = model.ToggleRumble = !model.ToggleRumble;
        rumble.Content = Loc.Get(on ? "Ui.StopRumble" : "RecordBox.AddRumble");
        model.AddMacroStep(new MacroStep(on ? RumbleBase + 255255 : RumbleBase, "", on ? StepType.ActDown : StepType.ActUp, StepOutput.Rumble));
        if (on) HoldEffect();
    }

    private void ToggleLightbar()
    {
        bool on = model.ToggleLightbar = !model.ToggleLightbar;
        lightbar.Content = Loc.Get(on ? "Ui.ResetLightbar" : "RecordBox.ChangeLightbarColor");
        model.AddMacroStep(new MacroStep(on ? LightbarBase + 255255255 : LightbarBase, "", on ? StepType.ActDown : StepType.ActUp, StepOutput.Lightbar));
        if (on) HoldEffect();
    }

    // Без записи пауз вибрация и цвет закончились бы в тот же миг, поэтому паузу добавляем сами. Её можно изменить.
    private void HoldEffect()
    {
        if (!model.RecordDelays) model.AddMacroStep(new MacroStep(MacroStep.WAIT_OFFSET + 500, "", StepType.Wait, StepOutput.None));
    }

    // ---- Проигрывание ----

    private const int CountdownSeconds = 3;
    private CancellationTokenSource started; // не null — отсчёт кончился, шаги идут

    private void TogglePlaying()
    {
        if (playing is null) _ = PlayAsync();
        else playing.Cancel();
    }

    private async Task PlayAsync()
    {
        using var run = playing = new CancellationTokenSource();
        var steps = model.MacroSteps.Select(s => s.Step).ToList();
        UpdateButtons();
        try
        {
            // Клавиши и мышь достанутся активному окну: даём время в него перейти.
            if (steps.Exists(s => s.OutputType == StepOutput.Key || s.OutputType == StepOutput.Button && s.Value is >= 256 and <= FifthMouse))
            {
                for (int left = CountdownSeconds; left > 0; left--)
                {
                    play.Content = Loc.Format("Ui.MacroCountdown", left);
                    await Task.Delay(1000, run.Token);
                }
            }
            play.Content = Loc.Get("Ui.MacroStop");
            if (!Host.Hub.running) Host.Hub.RefreshOutputKBMHandler(); // нажимать клавиши ядро готовится только при запуске службы
            started = run;
            int[] codes = steps.Select(s => s.Value).ToArray();
            await Task.Run(() => Mapping.TestMacro(PlayDevice(), codes, model.UseScanCode ? DS4KeyType.ScanCode : DS4KeyType.None,
                index => DispatcherQueue.TryEnqueue(() => ShowStep(run, index)), run.Token));
            await Task.Delay(100); // последние нажатия ещё в очереди окна
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            playing = started = null;
            play.Content = Loc.Get("Ui.MacroPlay");
            list.SelectedIndex = -1;
            UpdateButtons();
        }
    }

    private void ShowStep(CancellationTokenSource run, int index)
    {
        if (playing != run || index >= list.Items.Count) return;
        list.SelectedIndex = index;
        list.ScrollIntoView(list.Items[index]);
    }

    /// <summary>Контроллер для вибрации и подсветки: у профиля, открытого из списка, своего контроллера нет.</summary>
    private int PlayDevice()
    {
        var pads = Host.Hub.DS4Controllers;
        if (device < ControlService.CURRENT_DS4_CONTROLLER_LIMIT && pads[device] is not null) return device;
        return Math.Max(0, Array.FindIndex(pads, p => p is not null));
    }

    // ---- Правка шагов ----

    private static bool IsEditable(MacroStep step) =>
        step.ActType == StepType.Wait || step.ActType == StepType.ActDown && step.OutputType is StepOutput.Rumble or StepOutput.Lightbar;

    private void InsertWait() => model.InsertMacroStep(list.SelectedIndex >= 0 ? list.SelectedIndex : model.MacroSteps.Count,
        new MacroStep(MacroStep.WAIT_OFFSET + 100, "", StepType.Wait, StepOutput.None));

    private void DeleteSelected()
    {
        int index = list.SelectedIndex;
        if (index < 0) return;
        model.MacroSteps.RemoveAt(index);
        if (model.MacroSteps.Count > 0) list.SelectedIndex = Math.Min(index, model.MacroSteps.Count - 1);
    }

    /// <summary>Меню шага по правой кнопке мыши или клавише меню.</summary>
    private void OnContextRequested(UIElement sender, ContextRequestedEventArgs e)
    {
        var at = e.OriginalSource as DependencyObject;
        while (at is not null and not ListViewItem) at = VisualTreeHelper.GetParent(at);
        if (model.Recording || playing is not null || at is not ListViewItem row) return;
        int index = list.SelectedIndex = list.IndexFromContainer(row);
        var menu = new MenuFlyout();
        if (IsEditable(model.MacroSteps[index].Step)) menu.Items.Add(MenuItem("Ui.EditStep", EditSelected));
        menu.Items.Add(MenuItem("Ui.DeleteStep", DeleteSelected));
        if (e.TryGetPosition(row, out var point)) menu.ShowAt(row, point);
        else menu.ShowAt(row);
        e.Handled = true;
    }

    private void EditSelected()
    {
        int index = list.SelectedIndex;
        if (index < 0 || model.Recording || !IsEditable(model.MacroSteps[index].Step)) return;
        var step = model.MacroSteps[index].Step;
        var panel = new StackPanel { Spacing = 8 };

        void Set(int value)
        {
            step.Value = value;
            ((TextBlock)((StackPanel)list.Items[index]).Children[1]).Text = Describe(step);
        }
        NumberBox Number(string key, int value, int max)
        {
            var box = new DigitsBox
            {
                Header = Loc.Get(key), Value = value, Minimum = 0, Maximum = max, Width = 200,
                SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline,
            };
            panel.Children.Add(box);
            return box;
        }

        ColorPanel picker = null;
        if (step.ActType == StepType.Wait)
        {
            var wait = Number("Ui.WaitMs", step.Value - MacroStep.WAIT_OFFSET, 60000);
            wait.ValueChanged += (_, e) => { if (!double.IsNaN(e.NewValue)) Set(MacroStep.WAIT_OFFSET + (int)e.NewValue); };
        }
        else if (step.OutputType == StepOutput.Rumble)
        {
            int heavy = (step.Value - RumbleBase) / 1000, light = (step.Value - RumbleBase) % 1000;
            Strength("Heavy", heavy, value => heavy = value);
            Strength("Ui.RumbleLight", light, value => light = value);

            void Strength(string key, int value, Action<int> write)
            {
                string label = $"{Loc.Get(key)}, %";
                var field = new SliderField { Editable = false, Value = ToPercent(value) };
                AutomationProperties.SetName(field, label);
                field.ValueChanged += percent =>
                {
                    write((int)Math.Round(percent * 2.55));
                    Set(RumbleBase + heavy * 1000 + light);
                };
                panel.Children.Add(new TextBlock { Text = label });
                panel.Children.Add(field);
            }
        }
        else
        {
            picker = new ColorPanel { Color = model.MacroSteps[index].LightbarColorValue() };
            picker.Picked += color =>
            {
                Set(LightbarBase + color.R * 1_000_000 + color.G * 1000 + color.B);
                Lightbar.Preview(device, color);
            };
            panel.Children.Add(picker);
        }

        var flyout = new Flyout { Content = panel, FlyoutPresenterStyle = (Style)Application.Current.Resources["WideFlyoutStyle"] };
        flyout.Closed += (_, _) =>
        {
            picker?.Flush();
            Lightbar.EndPreview(device);
            UpdateButtons();
        };
        flyout.ShowAt((FrameworkElement)list.ContainerFromIndex(index) ?? edit);
    }

    // ---- Заготовки ----

    private async Task LoadPresetAsync()
    {
        string file = await Dialogs.OpenFileAsync(App.Current.Window.DialogOwner, ".txt");
        if (file is null) return;
        try
        {
            model.MacroSteps.Clear();
            model.LoadPresetFromFile(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or IndexOutOfRangeException)
        {
            App.Current.Window.ShowNotice(Loc.Get("RecordBox.LoadPreset"), ex.Message);
        }
    }

    private async Task SavePresetAsync()
    {
        string file = await Dialogs.SaveFileAsync(App.Current.Window.DialogOwner, "Macro", "Text", ".txt");
        if (file is null) return;
        try
        {
            model.SavePreset(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            App.Current.Window.ShowNotice(Loc.Get("RecordBox.SavePreset"), ex.Message);
        }
    }

    protected override void OnClosing(bool save)
    {
        playing?.Cancel();
        StopRecording();
        model.MacroSteps.CollectionChanged -= OnStepsChanged;
        if (save) model.ExportMacro();
        model.RevertControlsSettings();
        Lightbar.EndPreview(device);
    }
}
