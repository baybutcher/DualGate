using DS4Windows;
using DualGate.Controls;
using DualGate.Services;
using DS4WinWPF.DS4Forms.ViewModels;
using DS4WinWPF.DS4Forms.ViewModels.SpecialActions;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using ActionTypeId = DS4Windows.SpecialAction.ActionTypeId;

namespace DualGate.Views;

/// <summary>Особое действие: сочетание кнопок контроллера запускает макрос, программу, смену профиля и т. д.</summary>
public sealed partial class SpecialActionView : EditorView
{
    /// <summary>Имена кнопок, которые понимает ядро, и их подписи.</summary>
    private static readonly (string Tag, DS4Controls Control)[] Buttons =
    [
        ("Cross", DS4Controls.Cross), ("Circle", DS4Controls.Circle), ("Square", DS4Controls.Square), ("Triangle", DS4Controls.Triangle),
        ("Options", DS4Controls.Options), ("Share", DS4Controls.Share), ("PS", DS4Controls.PS), ("Mute", DS4Controls.Mute),
        ("Up", DS4Controls.DpadUp), ("Down", DS4Controls.DpadDown), ("Left", DS4Controls.DpadLeft), ("Right", DS4Controls.DpadRight),
        ("L1", DS4Controls.L1), ("R1", DS4Controls.R1), ("L2", DS4Controls.L2), ("R2", DS4Controls.R2),
        ("L2 Full Pull", DS4Controls.L2FullPull), ("R2 Full Pull", DS4Controls.R2FullPull), ("L3", DS4Controls.L3), ("R3", DS4Controls.R3),
        ("Left Touch", DS4Controls.TouchLeft), ("Right Touch", DS4Controls.TouchRight), ("Upper Touch", DS4Controls.TouchUpper), ("Multitouch", DS4Controls.TouchMulti),
        ("Touch Started", DS4Controls.TouchStarted), ("Touch Ended", DS4Controls.TouchEnded),
        ("Left Stick Up", DS4Controls.LYNeg), ("Left Stick Down", DS4Controls.LYPos), ("Left Stick Left", DS4Controls.LXNeg), ("Left Stick Right", DS4Controls.LXPos),
        ("Right Stick Up", DS4Controls.RYNeg), ("Right Stick Down", DS4Controls.RYPos), ("Right Stick Left", DS4Controls.RXNeg), ("Right Stick Right", DS4Controls.RXPos),
        ("Swipe Up", DS4Controls.SwipeUp), ("Swipe Down", DS4Controls.SwipeDown), ("Swipe Left", DS4Controls.SwipeLeft), ("Swipe Right", DS4Controls.SwipeRight),
        ("Tilt Up", DS4Controls.GyroZNeg), ("Tilt Down", DS4Controls.GyroZPos), ("Tilt Left", DS4Controls.GyroXPos), ("Tilt Right", DS4Controls.GyroXNeg),
        ("Function Left", DS4Controls.FnL), ("Function Right", DS4Controls.FnR),
        ("Bottom Left Paddle", DS4Controls.BLP), ("Bottom Right Paddle", DS4Controls.BRP),
        ("Capture", DS4Controls.Capture), ("SideL", DS4Controls.SideL), ("SideR", DS4Controls.SideR),
    ];

    // Любое касание, жест или наклон попадали бы в запись случайно, а «до упора» — вместе с самим курком.
    private static readonly DS4Controls[] NotRecorded =
    [
        DS4Controls.L2FullPull, DS4Controls.R2FullPull, DS4Controls.TouchStarted, DS4Controls.TouchEnded,
        DS4Controls.SwipeUp, DS4Controls.SwipeDown, DS4Controls.SwipeLeft, DS4Controls.SwipeRight,
        DS4Controls.GyroXPos, DS4Controls.GyroXNeg, DS4Controls.GyroZPos, DS4Controls.GyroZNeg,
    ];

    private static readonly (string Key, ActionTypeId Type)[] Types =
    [
        ("SpecialActionEdit.SelectAction", ActionTypeId.None),
        ("Macro", ActionTypeId.Macro),
        ("SpecialActionEdit.LaunchProgram", ActionTypeId.Program),
        ("SpecialActionEdit.LoadProfile", ActionTypeId.Profile),
        ("SpecialActionEdit.PressKey", ActionTypeId.Key),
        ("SpecialActionEdit.DisconnectBT", ActionTypeId.DisconnectBT),
        ("SpecialActionEdit.CheckBattery", ActionTypeId.BatteryCheck),
        ("SpecialActionEdit.MultiAction", ActionTypeId.MultiAction),
        ("SpecialActionEdit.SixAxisWheelCalib", ActionTypeId.SASteeringWheelEmulationCalibrate),
        ("SpecialActionEdit.CalibrateGyro", ActionTypeId.GyroCalibrate),
    ];

    private const int MaxHold = 60, ButtonColumns = 4;

    private readonly int device;
    private readonly SpecialActEditorViewModel model;
    private readonly MacroViewModel macro = new();
    private readonly LaunchProgramViewModel program = new();
    private readonly LoadProfileViewModel profile = new(Host.Current.Profiles);
    private readonly PressKeyViewModel key = new();
    private readonly SpecialActionViewModel disconnect = new(5), wheel = new(8), gyro = new(9);
    private readonly CheckBatteryViewModel battery = new();
    private readonly MultiActButtonViewModel multi = new();

    private readonly ContentControl host = new() { IsTabStop = false, HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox name = new() { MaxLength = 100, Width = 280 };
    private readonly SettingCard holdCard, typeCard;
    private readonly List<PadRecorder> recorders = [];
    // У ядра список один на оба действия, и кнопки возврата профиля оказались бы у клавиши.
    private readonly List<string> returnButtons = [], releaseButtons = [];
    private int hold; // секунд держать кнопки запуска; у ядра дробное, здесь целое
    private readonly InfoBar error = new() { Severity = InfoBarSeverity.Error, IsClosable = false };

    private ActionTypeId Type => model.TypeAssoc[model.ActionTypeIndex];

    /// <summary>Имя сохранённого действия.</summary>
    public string SavedName { get; private set; }

    public SpecialActionView(int device, SpecialAction action = null)
    {
        this.device = device;
        model = new SpecialActEditorViewModel(device, action);
        if (action is not null) Load(action);

        name.Text = model.ActionName ?? "";
        name.TextChanged += (_, _) => model.ActionName = name.Text.Trim();

        hold = (int)Math.Ceiling(action?.delayTime ?? 0);
        var seconds = new SliderField { Editable = false, Maximum = Math.Max(MaxHold, hold), Value = hold };
        seconds.ValueChanged += value => hold = (int)value;
        holdCard = Card("\uE916", "Ui.HoldSeconds", seconds);

        var type = new SteadyComboBox { Width = 280 };
        foreach (var (text, _) in Types) type.Items.Add(Loc.Get(text).Trim('-', ' '));
        type.SelectedIndex = Array.FindIndex(Types, t => t.Type == Type);
        type.SelectionChanged += (_, _) =>
        {
            model.ActionTypeIndex = Array.IndexOf(model.TypeAssoc, Types[type.SelectedIndex].Type);
            ShowOptions();
        };

        typeCard = Card("\uE945", "Ui.Action", type);
        ShowOptions();
        Content = Layout(Header(Title(Loc.Get("Ui.SpecialAction")), CancelButton(), Button("Save", Save, accent: true)), Scroll(new StackPanel
        {
            Spacing = 4,
            Children =
            {
                error,
                Card("\uE8AC", "Name", name),
                ButtonList("\uE7FC", "Trigger", model.ControlTriggerList, expanded: model.ControlTriggerList.Count == 0),
                holdCard,
                typeCard,
                host,
            },
        }));
    }

    // ---- Подписи для списка действий ----

    public static string TypeText(SpecialAction action)
    {
        var type = action.typeID == ActionTypeId.XboxGameDVR ? ActionTypeId.MultiAction : action.typeID;
        string text = Loc.Get(Types.First(t => t.Type == type).Key);
        string detail = type switch
        {
            ActionTypeId.Program => Path.GetFileNameWithoutExtension(action.details),
            ActionTypeId.Profile => action.details,
            ActionTypeId.Key when int.TryParse(action.details, out int code) => Names.OfKey(code),
            _ => "",
        };
        return string.IsNullOrEmpty(detail) ? text : $"{text}: {detail}";
    }

    public static string TriggerText(SpecialAction action) => string.Join(" + ", action.controls
        .Split('/', StringSplitOptions.RemoveEmptyEntries)
        .Select(tag => Array.Find(Buttons, b => b.Tag == tag) is { Tag: not null } button ? Names.Of(button.Control) : tag));

    private void Load(SpecialAction action)
    {
        model.LoadAction(action);
        model.ControlTriggerList.RemoveAll(string.IsNullOrEmpty);
        // У остальных действий в этом поле не кнопки, а параметры.
        if (UnloadButtons(action.typeID) is { } buttons) buttons.AddRange(model.ControlUnloadTriggerList.Where(b => !string.IsNullOrEmpty(b)));

        switch (action.typeID)
        {
            case ActionTypeId.Macro: macro.LoadAction(action); break;
            case ActionTypeId.Program: program.LoadAction(action); break;
            case ActionTypeId.Profile: profile.LoadAction(action); break;
            case ActionTypeId.Key: key.LoadAction(action); break;
            case ActionTypeId.DisconnectBT: disconnect.LoadAction(action); break;
            case ActionTypeId.BatteryCheck: battery.LoadAction(action); break;
            case ActionTypeId.SASteeringWheelEmulationCalibrate: wheel.LoadAction(action); break;
            case ActionTypeId.GyroCalibrate: gyro.LoadAction(action); break;
            case ActionTypeId.MultiAction:
            case ActionTypeId.XboxGameDVR: // старый вид того же действия
                model.ActionTypeIndex = Array.IndexOf(model.TypeAssoc, ActionTypeId.MultiAction);
                multi.LoadAction(action);
                break;
        }
    }

    private List<string> UnloadButtons(ActionTypeId type) => type switch
    {
        ActionTypeId.Profile => returnButtons,
        ActionTypeId.Key => releaseButtons,
        _ => null,
    };

    // ---- Поля ----

    private static SettingCard Card(string glyph, string key, FrameworkElement control)
    {
        AutomationProperties.SetName(control, Loc.Get(key));
        return new SettingCard { Glyph = glyph, Header = Loc.Get(key), Content = control };
    }

    /// <summary>Галочки с кнопками контроллера; порядок в списке ядра сохраняет порядок нажатия.</summary>
    private SmoothExpander ButtonList(string glyph, string titleKey, List<string> selected, bool expanded = false)
    {
        var names = Buttons.ToDictionary(b => b.Tag, b => Names.Of(b.Control));
        var record = new Button { Content = Loc.Get("Ui.Record") };
        var card = new SmoothExpander(glyph, Loc.Get(titleKey), record) { IsExpanded = expanded };
        var boxes = new Dictionary<string, CheckBox>();
        void Update()
        {
            card.Note = selected.Count == 0 ? Loc.Get("Ui.NotSet") : string.Join(" + ", selected.Select(t => names.GetValueOrDefault(t, t)));
            foreach (var (tag, box) in boxes) box.IsChecked = selected.Contains(tag);
        }

        PadRecorder recorder = null;
        recorder = new PadRecorder(Buttons.Select(b => b.Control).Except(NotRecorded), combo =>
        {
            selected.Clear();
            selected.AddRange(combo.Select(c => Array.Find(Buttons, b => b.Control == c).Tag));
            Update();
        }, () =>
        {
            record.Content = Loc.Get("Ui.Record");
            Update();
        });
        record.Click += (_, _) =>
        {
            if (recorder.IsRecording)
            {
                recorder.Stop();
                return;
            }
            StopRecording();
            error.IsOpen = !PadRecorder.CanRecord;
            if (error.IsOpen)
            {
                error.Message = Loc.Get("Ui.RecordNoPad");
                return;
            }
            recorder.Start();
            record.Content = Loc.Get("Ui.RecordStop");
            card.Note = Loc.Get("Ui.RecordPress");
        };
        card.Unloaded += (_, _) => recorder.Stop();
        recorders.Add(recorder);

        // Обычная сетка: VariableSizedWrapGrid перекладывает галочки заново на каждом шаге раскрытия.
        var grid = new Grid();
        for (int i = 0; i < ButtonColumns; i++) grid.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < Buttons.Length; i++)
        {
            var (tag, _) = Buttons[i];
            if (i % ButtonColumns == 0) grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(34) });
            var box = boxes[tag] = new CheckBox { Content = names[tag], MinWidth = 0 };
            box.Click += (_, _) =>
            {
                selected.Remove(tag);
                if (box.IsChecked == true) selected.Add(tag);
                Update();
            };
            Grid.SetRow(box, i / ButtonColumns);
            Grid.SetColumn(box, i % ButtonColumns);
            grid.Children.Add(box);
        }
        Update();
        card.Content = grid;
        return card;
    }

    private void StopRecording()
    {
        foreach (var recorder in recorders) recorder.Stop();
    }

    private void ShowOptions()
    {
        // У кнопки с несколькими действиями удержание — само по себе одно из действий.
        holdCard.Visibility = Type == ActionTypeId.MultiAction ? Visibility.Collapsed : Visibility.Visible;
        typeCard.Description = Type switch
        {
            ActionTypeId.SASteeringWheelEmulationCalibrate => Loc.Get("Ui.WheelCalibrationNote"),
            ActionTypeId.GyroCalibrate => Loc.Get("Ui.GyroActionNote"),
            _ => "",
        };
        host.Content = Type switch
        {
            ActionTypeId.Macro => MacroOptions(),
            ActionTypeId.Program => ProgramOptions(),
            ActionTypeId.Profile => ProfileOptions(),
            ActionTypeId.Key => KeyOptions(),
            ActionTypeId.BatteryCheck => BatteryOptions(),
            ActionTypeId.MultiAction => MultiOptions(),
            _ => null,
        };
    }

    private StackPanel MacroOptions()
    {
        var form = new Form(macro) { Cards = true };
        var record = new Button();
        record.Click += async (_, _) =>
        {
            var settings = macro.PrepareSettings();
            if (!await App.Current.Window.ShowEditorAsync(new MacroView(device, settings, false, full: false))) return;
            Replace(macro.Macro, settings);
            macro.UpdateMacroString();
            form.Refresh();
        };
        var card = (SettingCard)form.Icon("\uE7C8").Row(Loc.Get("Macro"), record);
        card.DescriptionWrapping = TextWrapping.NoWrap;
        form.OnRefresh(() =>
        {
            record.Content = Loc.Get(macro.Macro.Count > 0 ? "Ui.MacroEdit" : "Ui.MacroCreate");
            card.Description = string.IsNullOrEmpty(macro.Macrostring) ? Loc.Get("Ui.NotRecorded") : macro.Macrostring;
            ToolTipService.SetToolTip(card, macro.Macro.Count > 0 ? card.Description : null);
        });
        form.Icon("\uE765").Note(Loc.Get("Ui.MacroScanCodeNote")).Toggle("ScanCode", nameof(macro.UseScanCode));
        form.Icon("\uE74A").Note(Loc.Get("Ui.MacroReleaseNote")).Toggle("SpecialActionEdit.RunTriggerRelease", nameof(macro.RunTriggerRelease));
        form.Icon("\uE895").Note(Loc.Get("Ui.MacroSyncNote")).Toggle("SpecialActionEdit.SyncRun", nameof(macro.SyncRun));
        form.Icon("\uE72E").Note(Loc.Get("Ui.MacroKeepKeysNote")).Toggle("SpecialActionEdit.KeepKeyState", nameof(macro.KeepKeyState));
        form.Icon("\uE8EE").Note(Loc.Get("Ui.MacroRepeatNote")).Toggle("SpecialActionEdit.RepeatWhileHeld", nameof(macro.RepeatHeld));
        return form.Root;
    }

    private static void Replace(List<int> target, DS4ControlSettings settings)
    {
        target.Clear();
        target.AddRange(settings.action.actionMacro);
    }

    private StackPanel ProgramOptions()
    {
        var form = new Form(program) { Cards = true };
        var browse = new Button { Content = Loc.Get("Browse") };
        browse.Click += async (_, _) =>
        {
            string file = await Dialogs.OpenFileAsync(App.Current.Window.DialogOwner, ".exe", ".bat", ".cmd", "*");
            if (file is null) return;
            program.Filepath = file;
            form.Refresh();
        };
        var card = (SettingCard)form.Icon("\uECAA").Row(Loc.Get("Ui.ProgramPath"), browse);
        card.DescriptionWrapping = TextWrapping.NoWrap;
        form.OnRefresh(() =>
        {
            card.Description = string.IsNullOrEmpty(program.Filepath) ? Loc.Get("Ui.NotSet") : program.Filepath;
            ToolTipService.SetToolTip(card, program.Filepath);
        });
        form.Icon("\uE756").Text("Ui.Arguments", nameof(program.Arguments));
        return form.Root;
    }

    private StackPanel ProfileOptions()
    {
        var form = new Form(profile) { Cards = true };
        form.Icon("\uE77B").Choice("Ui.LoadedProfile", nameof(profile.ProfileIndex),
            [Loc.Get("Ui.NotSet"), .. Host.Current.Profiles.ProfileListCol.Select(p => p.Name)]);
        form.Icon("\uE7A7").Note(Loc.Get("Ui.ReturnOnReleaseNote")).Toggle("SpecialActionEdit.UnloadTriggerRelease", nameof(profile.AutoUntrigger));
        // Когда профиль возвращается сам, ядро на эти кнопки не смотрит.
        form.Add(ButtonList("\uE7FC", "Ui.ReturnButtons", returnButtons), () => !profile.AutoUntrigger);
        return form.Root;
    }

    private StackPanel KeyOptions()
    {
        var form = new Form(key) { Cards = true };
        var select = new Button { Content = Loc.Get("Browse") };
        select.Click += async (_, _) =>
        {
            var settings = key.PrepareSettings();
            if (!await App.Current.Window.ShowEditorAsync(new BindingView(device, settings, keyboardOnly: true))) return;
            key.ReadSettings(settings);
            form.Refresh();
        };
        var card = (SettingCard)form.Icon("\uE765").Row(Loc.Get("Ui.KeyName"), select);
        form.OnRefresh(() => card.Description = key.Value == 0
            ? Loc.Get("Ui.NotSet")
            : Names.Describe(DS4ControlSettings.ActionType.Key, new ControlActionData { actionKey = key.Value }, key.KeyType, DS4Controls.None, false, OutContType.X360));

        // Переключатель: первое нажатие зажимает клавишу, отпускают её эти кнопки.
        form.Add(ButtonList("\uE7FC", "Ui.ReleaseButtons", releaseButtons), () => key.IsToggle);
        form.Icon("\uE7A7").Choice("SpecialActionEdit.UntoggleKeyBy", nameof(key.PressReleaseIndex),
            [Loc.Get("SpecialActionEdit.PressingUnloadTrigger"), Loc.Get("SpecialActionEdit.ReleasingUnloadTrigger")], () => key.IsToggle);
        return form.Root;
    }

    private StackPanel BatteryOptions()
    {
        var form = new Form(battery) { Cards = true };
        form.Icon("\uEA8F").Toggle("SpecialActionEdit.ViaNotification", nameof(battery.Notification));
        form.Icon("\uE781").Toggle("SpecialActionEdit.ViaLightbar", nameof(battery.Lightbar));
        Color("Ui.ColorEmpty", () => battery.EmptyColor, c => battery.EmptyColor = c);
        Color("Ui.ColorFull", () => battery.FullColor, c => battery.FullColor = c);
        return form.Root;

        void Color(string text, Func<Windows.UI.Color> read, Action<Windows.UI.Color> write) =>
            form.Icon("\uE790").Color(text, read, color =>
            {
                write(color);
                Lightbar.Preview(device, color);
            }, () => battery.Lightbar, () => Lightbar.Preview(device, read()), () => Lightbar.EndPreview(device));
    }

    private StackPanel MultiOptions()
    {
        var form = new Form(multi) { Cards = true };
        Add("SpecialActionEdit.TapTrigger", multi.TapMacro, multi.PrepareTapSettings);
        Add("SpecialActionEdit.HoldTrigger", multi.HoldMacro, multi.PrepareHoldSettings);
        Add("SpecialActionEdit.DoubleTapTrigger", multi.DoubleTapMacro, multi.PrepareDoubleTapSettings);
        return form.Root;

        void Add(string text, List<int> steps, Func<DS4ControlSettings> prepare)
        {
            var button = new Button();
            button.Click += async (_, _) =>
            {
                var settings = prepare();
                if (!await App.Current.Window.ShowEditorAsync(new MacroView(device, settings, false, full: false))) return;
                Replace(steps, settings);
                form.Refresh();
            };
            var card = (SettingCard)form.Icon("\uE7C8").Row(Loc.Get(text), button);
            form.OnRefresh(() =>
            {
                button.Content = Loc.Get(steps.Count > 0 ? "Ui.MacroEdit" : "Ui.MacroCreate");
                card.Description = Loc.Get(steps.Count > 0 ? "SpecialActionEdit.MacroRecorded" : "Ui.NotRecorded");
            });
        }
    }

    // ---- Сохранение ----

    /// <summary>Модели ядра находят ошибки, но всё равно разрешают сохранить, поэтому проверяем сами.</summary>
    private string FindProblem()
    {
        if (string.IsNullOrWhiteSpace(model.ActionName)) return "Ui.ActionNoName";
        if (model.ActionName != model.SavedAction?.name && Global.GetActions().Exists(a => a.name == model.ActionName)) return "Resources:ActionExists";
        if (model.ControlTriggerList.Count == 0) return "Ui.ActionNoTrigger";
        return Type switch
        {
            ActionTypeId.None => "Ui.SelectActionPlain",
            ActionTypeId.Macro when macro.Macro.Count == 0 => "Ui.ActionNoMacro",
            ActionTypeId.Program when !File.Exists(program.Filepath) => "Ui.ActionNoProgram",
            ActionTypeId.Profile when profile.ProfileIndex <= 0 => "Ui.ActionNoProfile",
            ActionTypeId.Key when key.Value == 0 => "Ui.ActionNoKey",
            ActionTypeId.Key when key.IsToggle && releaseButtons.Count == 0 => "Ui.ActionNoUnload",
            ActionTypeId.BatteryCheck when !battery.Notification && !battery.Lightbar => "Ui.ActionNoStatus",
            ActionTypeId.BatteryCheck when battery.Lightbar && battery.EmptyColor == battery.FullColor => "Ui.ActionSameColors",
            ActionTypeId.MultiAction when multi.TapMacro.Count + multi.HoldMacro.Count + multi.DoubleTapMacro.Count == 0 => "Ui.ActionNoMacro",
            _ => null,
        };
    }

    private void Save()
    {
        string problem = FindProblem();
        error.IsOpen = problem is not null;
        if (problem is not null)
        {
            error.Message = Loc.Get(problem);
            error.StartBringIntoView();
            return;
        }

        var action = new SpecialAction("null", "null", "null", "null");
        model.ControlUnloadTriggerList.Clear();
        model.ControlUnloadTriggerList.AddRange(UnloadButtons(Type) ?? []);
        model.SetAction(action);
        macro.Delay = program.Delay = profile.Delay = key.Delay = battery.Delay = hold;
        disconnect.HoldInterval = wheel.HoldInterval = gyro.HoldInterval = hold;
        bool edit = model.EditMode;
        if (edit && model.SavedAction.name != model.ActionName)
        {
            Global.RemoveAction(model.SavedAction.name);
            edit = false;
        }
        switch (Type)
        {
            case ActionTypeId.Macro: macro.SaveAction(action, edit); break;
            case ActionTypeId.Program: program.SaveAction(action, edit); break;
            case ActionTypeId.Profile: profile.SaveAction(action, edit); break;
            case ActionTypeId.Key: key.SaveAction(action, edit); break;
            case ActionTypeId.DisconnectBT: disconnect.SaveAction(action, edit); break;
            case ActionTypeId.BatteryCheck: battery.SaveAction(action, edit); break;
            case ActionTypeId.MultiAction: multi.SaveAction(action, edit); break;
            case ActionTypeId.SASteeringWheelEmulationCalibrate: wheel.SaveAction(action, edit); break;
            case ActionTypeId.GyroCalibrate: gyro.SaveAction(action, edit); break;
        }
        SavedName = action.name;
        Close(true);
    }

    protected override void OnClosing(bool save)
    {
        StopRecording();
        Lightbar.EndPreview(device);
    }
}
