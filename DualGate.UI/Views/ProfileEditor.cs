using DS4Windows;
using DS4Windows.InputDevices;
using DualGate.Controls;
using DualGate.Services;
using DS4WinWPF;
using DS4WinWPF.DS4Control;
using DS4WinWPF.DS4Forms.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace DualGate.Views;

/// <summary>
/// Редактор профиля. Правки сразу попадают в ядро (в слот контроллера или в слот TEST_PROFILE_INDEX),
/// «Сохранить» пишет их в файл, «Отмена» перечитывает файл.
/// Разделы строятся по требованию: файлы ProfileEditor.*.cs. Редактор один на окно: при новом открытии в готовые
/// разделы подставляются данные профиля, поэтому модели нельзя запоминать при постройке — только через поля.
/// </summary>
public sealed partial class ProfileEditor : EditorView
{
    private sealed record Section(string Title, string Glyph, Func<FrameworkElement> Build, bool Xbox = true);

    private static MainWindow Window => App.Current.Window;

    private int device;
    private ProfileEntity profile;
    private readonly Section[] sections;
    private readonly Dictionary<Section, FrameworkElement> built = [];
    private readonly Dictionary<Section, List<Form>> sectionForms = [];
    private readonly HashSet<Section> seen = []; // показанные после открытия: прокрутка у них уже своя
    private List<Form> forms = []; // формы раздела, который открыт или строится
    private event Action ModelRead; // разделы обновляют то, что запомнили о прежнем профиле

    private readonly ListView menu = new() { SelectionMode = ListViewSelectionMode.Single, Width = 220, Padding = new Thickness(8, 0, 8, 8) };
    private readonly Grid host = new();
    private readonly TextBox nameBox;
    private readonly TextBlock nameText;
    private readonly Button applyButton;
    private readonly Grid header;

    private ProfileSettingsViewModel settings;
    private MappingListViewModel mapping;
    private SpecialActionsListViewModel actions;
    private AxialStickControlViewModel leftAxial, rightAxial;
    private bool dirty, debounceChanged, simulationChanged;

    private bool IsNew => profile is null;
    private bool HasSlot => device < ControlService.CURRENT_DS4_CONTROLLER_LIMIT;

    /// <summary>Подключённый контроллер, на котором проверяют профиль. Может быть null.</summary>
    private DS4Device Controller => settings.FuncDevNum < ControlService.CURRENT_DS4_CONTROLLER_LIMIT
        ? Host.Hub.DS4Controllers[settings.FuncDevNum]
        : null;

    public ProfileEditor()
    {
        sections =
        [
            new(Loc.Get("Controls"), "\uE7FC", BuildControls),
            new(Loc.Get("Ui.SpecialActions"), "\uE945", BuildActions),
            new(Loc.Get("Ui.Sticks"), "Sticks", BuildSticks),
            new(Loc.Get("Ui.TriggersTab"), "Triggers", BuildTriggers),
            new(Loc.Get("Ui.HxTriggers"), "Recoil", BuildAdaptiveTriggers, Xbox: false),
            new("Audio Haptics", "\uE995", BuildHaptics),
            new(Loc.Get("Ui.Gyroscope"), "Gyro", BuildGyro, Xbox: false),
            new(Loc.Get("Ui.Accelerometer"), "Axes", BuildSixAxis, Xbox: false),
            new(Loc.Get("Touchpad"), "\uEFA5", BuildTouchpad, Xbox: false),
            new(Loc.Get("Lightbar"), "\uEA80", BuildLightbar, Xbox: false),
            new(Loc.Get("Other"), "\uE713", BuildOther),
        ];

        nameBox = new TextBox
        {
            PlaceholderText = Loc.Get("Ui.ProfileName"),
            MaxWidth = 360,
            MaxLength = 100,
            HorizontalAlignment = HorizontalAlignment.Left,
            MinWidth = 260,
        };
        AutomationProperties.SetName(nameBox, Loc.Get("Ui.ProfileName"));
        // Событие приходит с опозданием, в том числе от очистки поля при открытии.
        nameBox.TextChanged += (_, _) => dirty |= IsNew && nameBox.Text.Length > 0;
        nameText = Title("");
        nameText.VerticalAlignment = VerticalAlignment.Center;
        applyButton = Button("Apply", () => _ = SaveAsync(close: false));
        header = Header(new Grid { Children = { nameBox, nameText } },
            Button("Ui.SelectPreset", () => _ = ReplaceWithPresetAsync()),
            Button("Cancel", () => _ = RequestCloseAsync()),
            applyButton,
            Button("Save", () => _ = SaveAsync(close: true), accent: true));

        foreach (var section in sections) menu.Items.Add(MenuItem(section.Glyph, section.Title));
        AutomationProperties.SetName(menu, Loc.Get("Profile"));
        menu.SelectionChanged += (_, _) => ShowSection();

        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        body.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(host, 1);
        var side = new Grid { Children = { BackItem(), menu } };
        side.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        side.RowDefinitions.Add(new RowDefinition());
        Grid.SetRow(menu, 1);
        body.Children.Add(side);
        body.Children.Add(host);
        Content = Layout(header, body);

        readoutTimer = new UiTimer(TimeSpan.FromMilliseconds(100), () =>
        {
            ReadPressedButton();
            ShowMotors();
        });
        Loaded += OnLoaded;
    }

    private static ListViewItem MenuItem(string glyph, string title)
    {
        var item = new ListViewItem
        {
            MinHeight = 38, // все разделы видны без прокрутки и в самом низком окне
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 12,
                Children = { PadIcon.Create(glyph), new TextBlock { Text = title } },
            },
        };
        AutomationProperties.SetName(item, title);
        return item;
    }

    /// <summary>«Назад» над разделами: «Отмена» без вопроса. Отдельный список, потому что выбрать этот пункт нельзя.</summary>
    private ListView BackItem()
    {
        var back = new ListView
        {
            SelectionMode = ListViewSelectionMode.None,
            IsItemClickEnabled = true,
            Padding = new Thickness(8, 0, 8, 0),
            Items = { MenuItem("\uE72B", Loc.Get("Ui.GoBack")) },
        };
        AutomationProperties.SetName(back, Loc.Get("Ui.GoBack"));
        back.ItemClick += (_, _) =>
        {
            if (!saving) Cancel();
        };
        return back;
    }

    /// <summary>Готовит редактор к показу.</summary>
    /// <param name="profile">null — новый профиль. Тогда до показа нужно вызвать <see cref="ChoosePresetAsync"/>.</param>
    public void Open(int device, ProfileEntity profile)
    {
        Reopen();
        (this.device, this.profile) = (device, profile);
        settings = null;
        dirty = debounceChanged = simulationChanged = false;
        host.Children.Clear(); // данные прежнего профиля показывать нельзя
        menu.SelectedIndex = -1;

        nameBox.Text = "";
        nameText.Text = profile?.Name ?? "";
        nameBox.Visibility = IsNew ? Visibility.Visible : Visibility.Collapsed;
        nameText.Visibility = applyButton.Visibility = IsNew ? Visibility.Collapsed : Visibility.Visible;
        header.IsHitTestVisible = IsNew; // пока профиль не прочитан, сохранять и заменять нечего
        opening = true;
    }

    private bool opening;

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!opening) return;
        opening = false;
        if (IsNew)
        {
            ShowSection(); // раздел собран до показа, прокрутку тогда было не вернуть
        }
        else
        {
            var shown = Completion;
            await LoadAsync();
            if (shown.IsCompleted) return;
            Motion.Appear(host, 32, 320);
            header.IsHitTestVisible = true;
        }
        readoutTimer.Start();
    }

    // ---- Загрузка ----

    /// <summary>Файл читается в фоне, когда окно редактора уже на экране: иначе нажатие на кнопку подвисает.</summary>
    private async Task LoadAsync()
    {
        if (device == Global.TEST_PROFILE_INDEX) Global.ProfilePath[device] = profile.Name;
        int index = device;
        var shown = Completion;
        await Task.Run(() => Global.LoadProfile(index, false, Host.Hub, false));
        if (!shown.IsCompleted) ReadModel();
    }

    /// <summary>Создаёт модели заново по тому, что сейчас лежит в ядре. Построенные разделы остаются и перечитывают их.</summary>
    private void ReadModel()
    {
        debounceChanged |= settings?.HasDebouncingMsChanged == true;
        simulationChanged |= settings?.HasUseDs3PitchRollSimChanged == true;

        settings = new ProfileSettingsViewModel(device);
        mapping = new MappingListViewModel(device, settings.ContType);
        actions = new SpecialActionsListViewModel(device);
        actions.LoadActions(IsNew);
        mapping.UpdateMappings();
        settings.UpdateLateProperties();
        leftAxial = new AxialStickControlViewModel(Global.LSModInfo[device]);
        rightAxial = new AxialStickControlViewModel(Global.RSModInfo[device]);

        FitController();
        seen.Clear();
        ModelRead?.Invoke();
        if (menu.SelectedIndex < 0) menu.SelectedIndex = 0;
        else ShowSection();
    }

    /// <summary>Рисунок и подписи кнопок. Без контроллера — DualShock 4.</summary>
    private PadModel pad;

    private string NameOf(DS4Controls control) => pad.NameOf(control);

    /// <summary>Под подключённый геймпад: его рисунок и подписи, а у Xbox — без разделов о том, чего у него нет.</summary>
    private void FitController()
    {
        var model = Controller is { } controller ? PadModels.For(controller) : PadModel.DualShock4;
        if (model == pad) return;
        pad = model;
        bool xbox = pad == PadModel.Xbox;
        // Разделы с названиями кнопок: назначения и курки
        built.Remove(sections[0]);
        built.Remove(sections[3]);
        for (int i = 0; i < sections.Length; i++)
            ((ListViewItem)menu.Items[i]).Visibility = xbox && !sections[i].Xbox ? Visibility.Collapsed : Visibility.Visible;
        if (menu.SelectedIndex >= 0 && xbox && !sections[menu.SelectedIndex].Xbox) menu.SelectedIndex = 0;
    }

    private void ShowSection()
    {
        StopMotors();
        if (menu.SelectedIndex < 0 || settings is null) return;
        var section = sections[menu.SelectedIndex];
        if (built.TryGetValue(section, out var view))
        {
            forms = sectionForms[section];
        }
        else
        {
            sectionForms[section] = forms = [];
            built[section] = view = section.Build();
        }
        RefreshForms();
        host.Children.Clear();
        host.Children.Add(view);
        if (!IsLoaded || !seen.Add(section)) return;
        view.UpdateLayout(); // без этого прокрутка вне окна не слушается
        Rewind(view);
    }

    private static void Rewind(UIElement view)
    {
        if (view is ScrollViewer { VerticalOffset: > 0 } scroll) scroll.ChangeView(null, 0, null, disableAnimation: true);
        else if (view is ListView { Items.Count: > 0 } list) list.ScrollIntoView(list.Items[0]);
        else if (view is Grid grid) foreach (var child in grid.Children) Rewind(child);
    }

    // Остальные разделы перечитают данные, когда их откроют.
    private void RefreshForms()
    {
        foreach (var form in forms) form.Refresh();
    }

    // ---- Шаблоны ----

    /// <summary>Спрашивает, с чего начать новый профиль. false — пользователь передумал.</summary>
    public async Task<bool> ChoosePresetAsync()
    {
        var choice = await AskPresetAsync(Loc.Get("Ui.NewProfile"), Loc.Get("PresetIntroText"), allowEmpty: true);
        if (choice is null) return false;
        choice();
        ReadModel();
        dirty = false;
        return true;
    }

    private async Task ReplaceWithPresetAsync()
    {
        var choice = await AskPresetAsync(Loc.Get("Ui.SelectPreset"), Loc.Get("Ui.ConfirmPreset"), allowEmpty: false);
        if (choice is null) return;
        choice();
        ReadModel();
        dirty = true;
    }

    /// <summary>Возвращает действие, которое применит выбранный шаблон, или null.</summary>
    private async Task<Action> AskPresetAsync(string title, string text, bool allowEmpty)
    {
        var model = new PresetOptionViewModel();
        var types = OutContTypeExtensions.All;
        var list = new ListView { SelectionMode = ListViewSelectionMode.Single };
        if (allowEmpty) list.Items.Add(PresetItem(Loc.Get("Ui.PresetNone"), null));
        foreach (var preset in model.PresetsList)
        {
            string key = preset.GetType().Name;
            // У одних классов ключ строки совпадает с именем, у KBMGyroMouse и GamepadGyroCamera нет слова Preset — так и в resx.
            list.Items.Add(PresetItem(Loc.Get(key + "Name"), Loc.Get(key + "Description")));
        }
        int offset = allowEmpty ? 1 : 0;

        var output = new SteadyComboBox { Header = Loc.Get("PresetOptWin.OutputController"), MinWidth = 220 };
        foreach (var type in types) output.Items.Add(Names.Of(type));
        output.SelectedIndex = 0;
        var missing = Note(Loc.Get("Ui.PadNeedsUsbip"));
        void ShowMissing() => missing.Visibility = output.IsEnabled && !Drivers.Usbip && types[output.SelectedIndex].NeedsUsbip()
            ? Visibility.Visible : Visibility.Collapsed;
        output.SelectionChanged += (_, _) => ShowMissing();
        list.SelectionChanged += (_, _) =>
        {
            int index = list.SelectedIndex - offset;
            output.IsEnabled = index >= 0 && model.PresetsList[index].OutputControllerChoice;
            ShowMissing();
        };
        list.SelectedIndex = 0;

        var dialog = new ContentDialog
        {
            Title = title,
            Content = new StackPanel
            {
                Spacing = 12,
                MinWidth = 420,
                Children = { new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, list, output, missing },
            },
            PrimaryButtonText = Loc.Get(allowEmpty ? "Ui.Create" : "Apply"),
            CloseButtonText = Loc.Get("Cancel"),
            DefaultButton = ContentDialogButton.Primary,
        };
        if (await Dialogs.ShowAsync(Window.DialogOwner, dialog) != ContentDialogResult.Primary) return null;

        int selected = list.SelectedIndex - offset;
        if (selected < 0) return () => Global.LoadBlankDevProfile(device, false, Host.Hub, false);
        model.PresetIndex = selected;
        var chosen = types[output.SelectedIndex];
        model.ControllerChoice = chosen.IsPlayStation() ? PresetOption.OutputContChoice.DualShock4 : PresetOption.OutputContChoice.Xbox360;
        return () =>
        {
            // Ядро знает шаблоны только для Xbox 360 и DS4, остальные отличаются от них лишь самим геймпадом.
            model.ApplyPreset(device);
            if (model.PresetsList[selected].OutputControllerChoice) Global.OutContType[device] = chosen;
        };
    }

    private static ListViewItem PresetItem(string name, string description)
    {
        var panel = new StackPanel { Padding = new Thickness(0, 6, 0, 6), Children = { new TextBlock { Text = name } } };
        if (description is not null)
        {
            panel.Children.Add(new TextBlock
            {
                Text = description,
                Style = (Style)Application.Current.Resources["SecondaryTextStyle"],
                TextWrapping = TextWrapping.Wrap,
            });
        }
        var item = new ListViewItem { Content = panel };
        AutomationProperties.SetName(item, name);
        return item;
    }

    // ---- Сохранение ----

    private bool saving;

    private async Task SaveAsync(bool close)
    {
        if (saving || settings is null) return;
        saving = true;
        try
        {
            string name = IsNew ? nameBox.Text.Trim() : profile.Name;
            if (IsNew && ProfileActions.CheckName(name) is { } error)
            {
                nameBox.Focus(FocusState.Programmatic);
                await Dialogs.MessageAsync(Window.DialogOwner, error.Length > 0 ? error : Loc.Get("Ui.ActionNoName"));
                return;
            }

            // Имитация гироскопа DS3 работает только с виртуальным DualShock 4.
            if (settings.UseDs3PitchRollSim) settings.TempConType = OutContType.DS4;
            if (debounceChanged || settings.HasDebouncingMsChanged) Global.DebouncingMsHasChanged();
            Global.BTPollRate[device] = settings.TempBTPollRateIndex;
            Global.OutContType[device] = settings.TempConType;

            try
            {
                Write(name);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                await Dialogs.MessageAsync(Window.DialogOwner, ex.Message);
                return;
            }

            dirty = false;
            bool restart = (simulationChanged || settings.HasUseDs3PitchRollSimChanged) && Host.Hub.running;
            if (close) Close(true);
            if (restart && close) _ = Host.Current.RestartServiceAsync(); // редактор уже могут открыть снова
        }
        finally
        {
            saving = false;
        }
    }

    private void Write(string name)
    {
        string previous = Global.ProfilePath[device];
        Global.ProfilePath[device] = Global.OlderProfilePath[device] = name;
        if (!IsNew)
        {
            profile.SaveProfile(device);
            profile.FireSaved();
            return;
        }

        // SaveProfile не сообщает об ошибке, поэтому проверяем сам файл.
        Global.SaveProfile(device, name);
        if (!File.Exists(ProfileActions.FileOf(name)))
        {
            Global.ProfilePath[device] = Global.OlderProfilePath[device] = previous;
            throw new IOException(Loc.Format("Ui.SaveFailed", ProfileActions.FileOf(name)));
        }
        Host.Current.Profiles.AddProfileSort(name);
        if (HasSlot) Host.Current.SelectProfile(device, name);
    }

    public override async Task RequestCloseAsync()
    {
        if (saving) return;
        if (dirty && !await Dialogs.ConfirmAsync(Window.DialogOwner, Loc.Get("Ui.UnsavedText"), Loc.Get("Resources:Confirm"))) return;
        Close(false);
    }

    protected override void OnClosing(bool save)
    {
        readoutTimer.Stop();
        StopMotors();
        if (settings is not null) settings.UseControllerReadout = false;
        Lightbar.EndPreview(device);
        if (!save) Restore();
        Global.CacheExtraProfileInfo(device);
    }

    /// <summary>Возвращает в ядро то, что записано в файле.</summary>
    private void Restore()
    {
        Global.outDevTypeTemp[device] = OutContType.X360;
        var connected = HasSlot ? Host.Hub.DS4Controllers[device] : null;
        int index = device;
        if (connected is null) Global.LoadProfile(index, false, Host.Hub);
        // Ждёт поток чтения контроллера, поэтому не в потоке интерфейса.
        // Занят дольше полусекунды (подключает виртуальный геймпад) — повторяем, иначе правки остались бы включены.
        else Task.Run(() =>
        {
            for (int i = 0; i < 40 && !connected.IsRemoving; i++)
                if (connected.HaltReportingRunAction(() => Global.LoadProfile(index, false, Host.Hub))) break;
        });
    }

    // ---- Общие части разделов ----

    private Form NewForm(Func<object> model = null, FormTable table = null, int column = 0)
    {
        var form = new Form(model ?? (() => settings)) { Table = table, Column = column };
        form.Changed += () => dirty = true;
        forms.Add(form);
        return form;
    }

    /// <summary>Форма раздела из карточек: поля одной ширины, пояснения под названиями.</summary>
    private Form NewCards()
    {
        var form = NewForm();
        form.EqualFields = true;
        return form;
    }

    /// <summary>Инверсия двух осей одним списком.</summary>
    private void Invert(Form form, string prefix)
    {
        void Set(string axis, bool on) => settings.GetType().GetProperty(prefix + "Invert" + axis).SetValue(settings, on);
        form.Choice("Ui.Invert", InvertNames(),
            () => (Get<bool>(prefix + "InvertX") ? 1 : 0) + (Get<bool>(prefix + "InvertY") ? 2 : 0),
            value =>
            {
                Set("X", (value & 1) != 0);
                Set("Y", (value & 2) != 0);
            });
    }

    private static string[] InvertNames() => Texts("None", "Ui.InvertHorizontal", "Ui.InvertVertical", "Ui.InvertBoth");

    private T Get<T>(string property) => (T)settings.GetType().GetProperty(property).GetValue(settings);

    private static string[] Texts(params string[] keys) => [.. keys.Select(Loc.Get)];

    private static void Tip(FrameworkElement element, string key) => ToolTipService.SetToolTip(element, Loc.Get(key));

    private static TextBlock Note(string text) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        Style = (Style)Application.Current.Resources["SecondaryTextStyle"],
    };

    /// <summary>Кривая отклика: список, а для своей кривой — точки и редактор.</summary>
    private void Curve(Form form, string prefix, Func<bool> visible = null, string label = "OutputCurve")
    {
        bool On() => visible?.Invoke() ?? true;
        bool Custom() => On() && Get<bool>(prefix + "CustomCurveSelected");
        form.Choice(label, prefix + "OutputCurveIndex",
            Texts("Linear", "EnhancedPrecision", "Quadratic", "Cubic", "EaseoutQuad", "EaseoutCubic", "Custom"), On);
        var open = new Button { Style = (Style)Application.Current.Resources["IconButtonStyle"], Content = new FontIcon { Glyph = "\uE8A7", FontSize = 14 } };
        AutomationProperties.SetName(open, Loc.Get("Ui.CurveEditor"));
        ToolTipService.SetToolTip(open, Loc.Get("Ui.CurveEditor"));
        open.Click += (_, _) => settings.LaunchCurveEditor(Get<string>(prefix + "CustomCurve"));
        form.Text("Ui.CurveValue", prefix + "CustomCurve", Custom, open);
    }

    /// <summary>Строка, в которой назначают действие для жеста или наклона.</summary>
    private void Bind(Form form, DS4Controls control, string text = null, Func<bool> visible = null, string tip = null)
    {
        MappedControl Mapped() => mapping.ControlMap[control];
        text ??= Names.Of(control);
        var label = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 300 };
        var button = new Button { Content = label, MinWidth = 180 };
        button.Click += (_, _) => _ = BindAsync(Mapped());
        form.OnRefresh(() =>
        {
            label.Text = Describe(Mapped());
            AutomationProperties.SetName(button, $"{text}: {label.Text}");
        });
        form.Row(text, button, visible, tip is null ? null : Loc.Get(tip));
    }

    private string Describe(MappedControl mapped)
    {
        string shift = Names.ShiftBinding(mapped.Setting, settings.TempConType);
        string regular = Names.Binding(mapped.Setting, settings.TempConType);
        return shift.Length > 0 ? $"{regular} · {shift}" : regular;
    }

    private bool binding;

    private async Task BindAsync(MappedControl mapped)
    {
        if (binding) return;
        binding = true;
        try
        {
            if (!await Window.ShowEditorAsync(new BindingView(device, mapped.Setting))) return;
            mapped.UpdateMappingName();
            AfterBinding();
        }
        finally
        {
            binding = false;
        }
    }

    private void AfterBinding()
    {
        Global.CacheProfileCustomsFlags(device);
        dirty = true;
        refreshControls?.Invoke();
        RefreshForms();
    }

    // ---- Кнопки, которые включают гироскоп или отменяют инверсию ----

    /// <summary>Порядок задан ядром: номер в списке хранится в профиле.</summary>
    private static List<(string Text, int Tag)> TriggerItems()
    {
        List<string> names =
        [
            .. new[]
            {
                DS4Controls.Cross, DS4Controls.Circle, DS4Controls.Square, DS4Controls.Triangle,
                DS4Controls.L1, DS4Controls.L2, DS4Controls.R1, DS4Controls.R2,
                DS4Controls.DpadUp, DS4Controls.DpadDown, DS4Controls.DpadLeft, DS4Controls.DpadRight,
                DS4Controls.L3, DS4Controls.R3,
            }.Select(Names.Of),
            Loc.Get("Ui.FingerOnTouchpad"),
            Loc.Get("Ui.TwoFingers"),
            Names.Of(DS4Controls.Options),
            Names.Of(DS4Controls.Share),
            Names.Of(DS4Controls.PS),
            Loc.Get("Ui.TouchpadClick"),
            .. new[]
            {
                DS4Controls.Mute, DS4Controls.SideL, DS4Controls.SideR, DS4Controls.FnL, DS4Controls.FnR, DS4Controls.BLP, DS4Controls.BRP,
            }.Select(Names.Of),
        ];
        return [.. names.Select((text, index) => (text, index))];
    }

    private const int AlwaysOn = -1;

    private void GyroTriggers(Form form, Func<string> read, Action<string> write, Func<bool> visible)
    {
        var items = TriggerItems();
        items.Insert(0, (Loc.Get("Ui.AlwaysOn"), AlwaysOn));
        form.CheckList("Ui.Triggers", items,
            () =>
            {
                var set = (read() ?? "").Split(',').Select(t => int.TryParse(t, out int id) ? id : AlwaysOn).ToHashSet();
                return set.Contains(AlwaysOn) ? new HashSet<int> { AlwaysOn } : set;
            },
            (set, clicked) =>
            {
                // «Всегда» и отдельные кнопки исключают друг друга; ничего не отмечено — тоже «всегда».
                if (clicked != AlwaysOn) set.Remove(AlwaysOn);
                write(set.Count == 0 || set.Contains(AlwaysOn) ? "-1" : string.Join(',', set.Order()));
            }, visible);
    }
}
