using DS4Windows;
using DualGate.Controls;
using DualGate.Services;
using DS4WinWPF.DS4Forms.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using OutType = DS4WinWPF.DS4Forms.ViewModels.OutBinding.OutType;
using Rect = Windows.Foundation.Rect;

namespace DualGate.Views;

/// <summary>
/// Что делает кнопка контроллера: кнопка виртуального геймпада, клавиша, мышь или макрос, а также вибрация и цвет.
/// Нажатие на кнопку или клавишу сразу сохраняет и закрывает, как в прежнем интерфейсе; «По умолчанию» и «Отключено» ждут «Сохранить».
/// </summary>
public sealed partial class BindingView : EditorView
{
    private readonly BindingWindowViewModel model;
    private readonly DS4ControlSettings settings;
    private readonly int device;
    private readonly bool keyboardOnly;
    private readonly OutContType output;

    // Вкладки строятся при первом открытии: одна клавиатура — больше сотни кнопок.
    private readonly Func<UIElement>[] builders;
    private readonly UIElement[] built = new UIElement[4];
    private int shownTab;
    private readonly ProgressRing loadingRing = new() { IsActive = false, Width = 40, Height = 40 };
    private readonly Grid body = new();
    private readonly SelectorBar tabs = new();

    private GamepadPicture picture;
    private MousePicture mouse;
    private readonly Dictionary<X360Controls, Button> plainButtons = []; // кнопки, которых нет на рисунке
    private KeyboardPad keyboard;
    private Button capture;
    private readonly CheckBox scanCode = new() { Content = Loc.Get("ScanCode"), MinWidth = 0 };
    private readonly CheckBox toggle = new() { Content = Loc.Get("Toggle"), MinWidth = 0 };
    private readonly ContentControl extrasHost = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };

    private readonly SteadyComboBox modifier = new() { Width = 200 }; // 0 — без модификатора, дальше номера shiftTrigger ядра
    private readonly TextBlock hint = new()
    {
        Style = (Style)Application.Current.Resources["SecondaryTextStyle"],
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, -6, 0, 0),
    };
    private Button defaultButton, unboundButton, macroButton;
    private bool capturing, loading;

    private OutBinding Binding => model.ActionBinding;

    /// <param name="keyboardOnly">Нужна только клавиша: для особого действия «Нажать клавишу».</param>
    public BindingView(int device, DS4ControlSettings settings, bool keyboardOnly = false)
    {
        this.device = device;
        this.settings = settings;
        this.keyboardOnly = keyboardOnly;
        model = new BindingWindowViewModel(device, settings);
        output = Global.outDevTypeTemp[device];
        // Модификатор, которому назначена только вибрация или подсветка, модель сама не читает.
        if (!string.IsNullOrEmpty(settings.shiftExtras)) model.ShiftOutBind.ShiftTrigger = settings.shiftTrigger;
        model.ActionBinding = model.CurrentOutBind;

        // Клавиши Tab, пробел и стрелки иначе достанутся навигации.
        PreviewKeyDown += OnPreviewKeyDown;
        scanCode.Click += (_, _) => Binding.HasScanCode = scanCode.IsChecked == true;
        toggle.Click += (_, _) => Binding.Toggle = toggle.IsChecked == true;

        builders = [BuildController, BuildKeyboard, BuildMouse, BuildExtrasTab];
        Content = Layout(Header(keyboardOnly ? Title(Loc.Get("Ui.SelectActionPlain")) : BuildChoices(), CancelButton(), SaveButton()), BuildBody());
        Refresh();
        Loaded += (_, _) =>
        {
            if (loadingRing.IsActive) BuildAfterFrame();
        };
        ShowTab(keyboardOnly || Binding.outputType == OutType.Key ? 1 : Shown is { } button && OutBinding.IsMouseRange(button) ? 2 : 0);
    }

    // ---- Разметка ----

    /// <summary>
    /// В шапке: готовые варианты и модификатор. Как в прежнем интерфейсе, обычное действие и действие с модификатором
    /// правятся независимо: список выбирает, какое из них сейчас меняет окно. Записываются всегда оба.
    /// </summary>
    private StackPanel BuildChoices()
    {
        defaultButton = Button("Default", PickDefault);
        unboundButton = Button("Unbound", PickUnbound);
        macroButton = Button("BindingWin.RecordAMacro", () => _ = RecordMacroAsync());
        AutomationProperties.SetName(modifier, Loc.Get("ShiftModifier"));
        modifier.Items.Add(Loc.Get("Ui.NoModifier"));
        foreach (string name in Names.ShiftTriggers.Skip(1)) modifier.Items.Add(name);
        modifier.SelectionChanged += (_, _) =>
        {
            if (loading || modifier.SelectedIndex < 0) return;
            StopRumble();
            if (modifier.SelectedIndex > 0) model.ShiftOutBind.ShiftTrigger = modifier.SelectedIndex;
            model.ActionBinding = modifier.SelectedIndex > 0 ? model.ShiftOutBind : model.CurrentOutBind;
            Refresh();
        };
        return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { defaultButton, unboundButton, modifier, macroButton } };
    }

    private Grid BuildBody()
    {
        var grid = new Grid { Padding = new Thickness(20, 0, 20, 16), RowSpacing = 4 };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition());

        var top = new StackPanel { Children = { hint, tabs } };
        top.Visibility = keyboardOnly ? Visibility.Collapsed : Visibility.Visible;
        foreach (string key in new[] { "Ui.Controller", "Ui.Keyboard", "Ui.MouseButtons", "Extra" })
            tabs.Items.Add(new SelectorBarItem { Text = Loc.Get(key) });
        tabs.Margin = new Thickness(-12, 0, 0, 0); // подписи вровень с кнопками над ними
        tabs.SelectionChanged += (_, _) => ShowTab(tabs.Items.IndexOf(tabs.SelectedItem));
        grid.Children.Add(top);
        body.Children.Add(loadingRing);
        Grid.SetRow(body, 1);
        grid.Children.Add(body);
        return grid;
    }

    private void ShowTab(int index)
    {
        if (index < 0) return;
        if (tabs.SelectedItem != tabs.Items[index]) tabs.SelectedItem = tabs.Items[index];
        shownTab = index;
        for (int i = 0; i < built.Length; i++)
            if (built[i] is { } tab) tab.Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;
        loadingRing.IsActive = built[index] is null;
        if (loadingRing.IsActive && IsLoaded) BuildAfterFrame();
    }

    /// <summary>Сначала окно с индикатором попадает на экран, потом строится вкладка: рисунок занимает до четверти секунды.</summary>
    private void BuildAfterFrame()
    {
        int index = shownTab, frames = 0;
        CompositionTarget.Rendering += OnFrame;

        void OnFrame(object sender, object e)
        {
            if (++frames < 3) return;
            CompositionTarget.Rendering -= OnFrame;
            if (Completion.IsCompleted || index != shownTab || built[index] is not null) return;
            var tab = built[index] = builders[index]();
            body.Children.Add(tab);
            Refresh();
            loadingRing.IsActive = false;
            Motion.Appear(tab, 16, 250);
        }
    }

    private Grid BuildController()
    {
        picture = new GamepadPicture();
        picture.Model = output switch
        {
            OutContType.X360 or OutContType.XboxOne => PadModel.Xbox,
            OutContType.DualSense => PadModel.DualSense,
            OutContType.DualSenseEdge => PadModel.DualSenseEdge,
            OutContType.Switch2Pro => PadModel.Switch,
            _ => PadModel.DualShock4,
        };
        picture.MakeStatic(share: output == OutContType.XboxOne);
        var image = new HotspotImage(GamepadPicture.StaticWidth, picture.StaticHeight, picture) { MaxWidth = 640 };

        void Add(X360Controls control, Rect spot) => AddSpot(image, control, spot);

        // Сначала сам стик, потом его направления — они лежат поверх.
        foreach (var control in new[]
        {
            X360Controls.LT, X360Controls.RT, X360Controls.LB, X360Controls.RB, X360Controls.Y, X360Controls.B, X360Controls.A, X360Controls.X,
            X360Controls.Guide, X360Controls.Back, X360Controls.Start,
            X360Controls.LS, X360Controls.LYNeg, X360Controls.LXPos, X360Controls.LYPos, X360Controls.LXNeg,
            X360Controls.RS, X360Controls.RYNeg, X360Controls.RXPos, X360Controls.RYPos, X360Controls.RXNeg,
            X360Controls.DpadUp, X360Controls.DpadRight, X360Controls.DpadDown, X360Controls.DpadLeft,
        }) Add(control, picture.Spot(OnPicture(control)));
        if (picture.Model.IsPlayStation()) Add(X360Controls.TouchpadClick, picture.TouchpadSpot);
        else if (output is OutContType.XboxOne or OutContType.Switch2Pro) Add(X360Controls.Capture, picture.Spot(DS4Controls.Capture));

        if (output is OutContType.DualSense or OutContType.DualSenseEdge) Add(X360Controls.Mute, picture.Spot(DS4Controls.Mute));
        if (output == OutContType.DualSenseEdge)
            foreach (var control in new[] { X360Controls.BLP, X360Controls.BRP, X360Controls.FnL, X360Controls.FnR }) Add(control, picture.Spot(OnPicture(control)));

        var root = new Grid { RowSpacing = 12 };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition());
        root.Children.Add(BuildExtraButtons());
        Grid.SetRow(image, 1);
        root.Children.Add(image);
        return root;
    }

    /// <summary>Кнопки, которых нет на рисунке: у Switch.</summary>
    private StackPanel BuildExtraButtons()
    {
        X360Controls[] controls = output switch
        {
            OutContType.Switch2Pro => [X360Controls.BLP, X360Controls.BRP, X360Controls.Mute],
            _ => [],
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var control in controls)
        {
            var button = new Button { Content = Names.Of(control, output) };
            button.Click += (_, _) => Pick(control);
            plainButtons[control] = button;
            row.Children.Add(button);
        }
        if (controls.Length == 0) row.Visibility = Visibility.Collapsed;
        return row;
    }

    private void AddSpot(HotspotImage image, X360Controls control, Rect spot)
    {
        var button = image.Add(spot.X, spot.Y, spot.Width, spot.Height, Names.Of(control, output), () => Pick(control));
        button.PointerEntered += (_, _) => Light(control);
        button.GotFocus += (_, _) => Light(control);
        button.PointerExited += (_, _) => Light(Shown);
        button.LostFocus += (_, _) => Light(Shown);
    }

    /// <summary>Показывает действие нажатым на рисунках геймпада и мыши.</summary>
    private void Light(X360Controls? control)
    {
        picture?.Highlight(OnPicture(control), control == X360Controls.TouchpadClick);
        mouse?.Highlight(control);
    }

    /// <summary>Чем эта кнопка нарисована.</summary>
    private static DS4Controls OnPicture(X360Controls? control) => control switch
    {
        X360Controls.A => DS4Controls.Cross, X360Controls.B => DS4Controls.Circle, X360Controls.X => DS4Controls.Square, X360Controls.Y => DS4Controls.Triangle,
        X360Controls.LB => DS4Controls.L1, X360Controls.RB => DS4Controls.R1, X360Controls.LT => DS4Controls.L2, X360Controls.RT => DS4Controls.R2,
        X360Controls.LS => DS4Controls.L3, X360Controls.RS => DS4Controls.R3,
        X360Controls.Back => DS4Controls.Share, X360Controls.Start => DS4Controls.Options, X360Controls.Guide => DS4Controls.PS, X360Controls.Capture => DS4Controls.Capture,
        X360Controls.Mute => DS4Controls.Mute, X360Controls.FnL => DS4Controls.FnL, X360Controls.FnR => DS4Controls.FnR,
        X360Controls.BLP => DS4Controls.BLP, X360Controls.BRP => DS4Controls.BRP,
        X360Controls.DpadUp => DS4Controls.DpadUp, X360Controls.DpadRight => DS4Controls.DpadRight,
        X360Controls.DpadDown => DS4Controls.DpadDown, X360Controls.DpadLeft => DS4Controls.DpadLeft,
        X360Controls.LXNeg => DS4Controls.LXNeg, X360Controls.LXPos => DS4Controls.LXPos, X360Controls.LYNeg => DS4Controls.LYNeg, X360Controls.LYPos => DS4Controls.LYPos,
        X360Controls.RXNeg => DS4Controls.RXNeg, X360Controls.RXPos => DS4Controls.RXPos, X360Controls.RYNeg => DS4Controls.RYNeg, X360Controls.RYPos => DS4Controls.RYPos,
        _ => DS4Controls.None,
    };

    private StackPanel BuildKeyboard()
    {
        keyboard = new KeyboardPad(PickKey);
        capture = Button("Ui.OtherKey", () => SetCapturing(!capturing));
        capture.LostFocus += (_, _) => SetCapturing(false);
        return new StackPanel
        {
            Spacing = 16,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                keyboard,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Children = { capture, scanCode, toggle } },
            },
        };
    }

    private HotspotImage BuildMouse()
    {
        mouse = new MousePicture();
        var image = new HotspotImage(MousePicture.PictureWidth, MousePicture.PictureHeight, mouse) { MaxWidth = 900 };
        foreach (var (control, _, spot) in mouse.Parts) AddSpot(image, control, spot);
        return image;
    }

    /// <summary>Сила моторов в процентах: в профиле она от 0 до 255.</summary>
    private sealed class Motors(OutBinding binding)
    {
        public int Strong { get => (int)Math.Round(binding.HeavyRumble / 2.55); set => binding.HeavyRumble = (int)Math.Round(value * 2.55); }
        public int Weak { get => (int)Math.Round(binding.LightRumble / 2.55); set => binding.LightRumble = (int)Math.Round(value * 2.55); }
    }

    /// <summary>Карточки вровень с шапкой, полоса прокрутки — в отступе окна.</summary>
    private ScrollViewer BuildExtrasTab()
    {
        extrasHost.Margin = new Thickness(0, 0, 16, 0);
        return new ScrollViewer { Content = extrasHost, Margin = new Thickness(0, 0, -16, 0) };
    }

    private StackPanel BuildExtras()
    {
        var binding = Binding;
        var power = new Form(new Motors(binding)) { EqualFields = true };
        power.Group("Ui.ExtraRumble");
        power.Number("Ui.StrongMotor", nameof(Motors.Strong), 0, 100);
        power.Number("Ui.WeakMotor", nameof(Motors.Weak), 0, 100);
        var test = new Button { Content = Loc.Get("Ui.ExtraCheckStart"), HorizontalAlignment = HorizontalAlignment.Stretch };
        test.Click += (_, _) => ToggleRumble(test);
        power.Note(Loc.Get("Ui.ExtraCheckNote")).Row(Loc.Get("Ui.ExtraCheck"), test);
        power.Changed += () =>
        {
            if (model.RumbleActive) SendRumble();
        };

        var root = new StackPanel { Spacing = 4, Children = { power.Root, LightCard(binding) } };
        if (!binding.IsShift()) root.Children.Add(MacroCard(binding)); // макрос подсветки ядро хранит только для обычного назначения

        // Включение добавляет ниже отдельный пункт с самой чувствительностью.
        var mouseSpeed = new Form(binding) { Cards = true, EqualFields = true };
        mouseSpeed.Icon("\uE962").Note(Loc.Get("Ui.ExtraMouseNote")).Toggle("Ui.ExtraMouse", nameof(binding.UseMouseSens));
        var speed = mouseSpeed.Icon("\uE9E9").Number("Ui.MouseSensitivityValue", nameof(binding.MouseSens), 0, 255, visible: () => binding.UseMouseSens);
        bool shown = binding.UseMouseSens;
        mouseSpeed.Changed += () =>
        {
            if (binding.UseMouseSens && !shown) speed.DispatcherQueue.TryEnqueue(() => speed.StartBringIntoView()); // в низком окне он за краем
            shown = binding.UseMouseSens;
        };
        root.Children.Add(mouseSpeed.Root);
        return root;
    }

    /// <summary>Как «Своя подсветка» у контроллера: включение раскрывает палитру.</summary>
    private SmoothExpander LightCard(OutBinding binding)
    {
        var picker = new ColorPanel { Color = binding.ExtrasColorMedia };
        picker.Picked += color =>
        {
            binding.UpdateExtrasColor(color);
            Lightbar.Preview(device, color);
        };
        var flash = new Form(binding) { EqualFields = true };
        flash.Note(Loc.Get("Ui.ExtraFlashNote")).Number("Ui.ExtraFlash", nameof(binding.FlashRate), 0, 20);
        var card = SwitchCard("\uE790", "Ui.LightbarColor", "Ui.ExtraLightNote", binding.UseExtrasColor, on => binding.UseExtrasColor = on,
            new StackPanel { Spacing = 8, Children = { picker, flash.Root } });
        card.RegisterPropertyChangedCallback(Expander.IsExpandedProperty, (_, _) =>
        {
            if (card.IsExpanded)
            {
                picker.Color = binding.ExtrasColorMedia; // выключение возвращает белый
                Lightbar.Preview(device, picker.Color);
            }
            else
            {
                picker.Flush(); // иначе последний цвет придёт уже после закрытия
                Lightbar.EndPreview(device);
            }
        });
        return card;
    }

    /// <summary>Карточка с переключателем: включение раскрывает её, выключенная не раскрывается.</summary>
    private static SmoothExpander SwitchCard(string glyph, string title, string note, bool on, Action<bool> write, FrameworkElement content)
    {
        var toggle = CardToggle(on);
        AutomationProperties.SetName(toggle, Loc.Get(title));
        var card = new SmoothExpander(glyph, Loc.Get(title), toggle) { Content = content, Note = Loc.Get(note), CanExpand = on };
        toggle.Toggled += (_, _) =>
        {
            if (!toggle.IsOn) card.IsExpanded = false;
            write(toggle.IsOn);
            card.CanExpand = toggle.IsOn;
            if (toggle.IsOn) card.IsExpanded = true;
        };
        return card;
    }

    private static ToggleSwitch CardToggle(bool on) => new()
    {
        Style = (Style)Application.Current.Resources["CardToggleStyle"],
        IsOn = on,
        Margin = new Thickness(0, -4, -12, -4), // справа в самом переключателе 12 пустых точек
        VerticalAlignment = VerticalAlignment.Center,
    };

    private SettingCard MacroCard(OutBinding binding)
    {
        var active = CardToggle(false);
        AutomationProperties.SetName(active, Loc.Get("Ui.ExtraColors"));
        var edit = new Button { VerticalAlignment = VerticalAlignment.Center };
        void Show()
        {
            int count = binding.LightbarMacro.Macro.Count;
            edit.Content = count > 0 ? $"{Loc.Get("Ui.ExtraEdit")} ({count})" : Loc.Get("Ui.ExtraCreate");
            active.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
            active.IsOn = binding.LightbarMacro.Active;
        }
        Show();
        active.Toggled += (_, _) =>
        {
            if (binding.LightbarMacro.Active != active.IsOn) binding.LightbarMacro = Copy(binding.LightbarMacro, active.IsOn);
        };
        edit.Click += async (_, _) =>
        {
            var editor = new LightbarMacroView(binding.LightbarMacro, device);
            if (!await App.Current.Window.ShowEditorAsync(editor)) return;
            binding.LightbarMacro = Copy(editor.Result, editor.Result.Macro.Count > 0);
            Show();
        };
        return new SettingCard
        {
            Glyph = "\uE8EE",
            Header = Loc.Get("Ui.ExtraColors"),
            Description = Loc.Get("Ui.ExtraColorsNote"),
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Children = { edit, active } },
        };
    }

    private static LightbarMacro Copy(LightbarMacro source, bool active) =>
        new(active, [.. source.Macro], source.Trigger, source.CancelCurrent);

    // ---- Состояние ----

    /// <summary>Кнопка, которая сейчас назначена, включая назначение по умолчанию.</summary>
    private X360Controls? Shown => Binding.outputType switch
    {
        OutType.Button => Binding.control,
        OutType.Default when !Binding.IsShift() => Global.defaultButtonMapping[(int)settings.control],
        _ => null,
    };

    private void Refresh()
    {
        loading = true;
        var binding = Binding;
        modifier.SelectedIndex = keyboardOnly ? -1 : binding.IsShift() ? Math.Clamp(binding.ShiftTrigger, 0, modifier.Items.Count - 1) : 0;
        scanCode.IsChecked = binding.HasScanCode;
        toggle.IsChecked = binding.Toggle;
        loading = false;

        var shown = Shown;
        Light(shown);
        foreach (var (control, button) in plainButtons) SetAccent(button, control == shown);
        keyboard?.Mark(binding.outputType == OutType.Key ? binding.outkey : 0);
        if (!keyboardOnly)
        {
            SetAccent(defaultButton, binding.outputType == OutType.Default);
            SetAccent(unboundButton, binding.outputType == OutType.Button && binding.control == X360Controls.Unbound);
            SetAccent(macroButton, binding.outputType == OutType.Macro);
            hint.Text = !binding.IsShift() ? Loc.Get("Ui.ModifierHint")
                : Loc.Format("Ui.ModifierHintOn", settings.control == DS4Controls.None ? modifier.SelectedItem : $"{modifier.SelectedItem} + {Names.Of(settings.control)}");
            if (built[3] is not null) extrasHost.Content = BuildExtras();
        }

        string title = settings.control == DS4Controls.None ? Loc.Get("Ui.SelectActionPlain") : Loc.Format("Ui.SelectAction", Names.Of(settings.control));
        string now = Describe(model.CurrentOutBind);
        // Видно и без выбора модификатора: иначе не узнать, что второе действие есть.
        var shift = model.ShiftOutBind;
        if (!keyboardOnly && shift.ShiftTrigger > 0 && (shift.outputType != OutType.Default || shift.IsUsingExtras()))
            now += $" · {modifier.Items[Math.Clamp(shift.ShiftTrigger, 0, modifier.Items.Count - 1)]} + {(shift.outputType == OutType.Default ? Loc.Get("Extra").ToLower() : Describe(shift))}";
        WindowTitle = Loc.Format("Ui.ActionTitle", title, now);
    }

    private string Describe(OutBinding binding) => binding.outputType switch
    {
        OutType.Key when binding.outkey != 0 => Names.OfKey(binding.outkey),
        OutType.Key => Loc.Get("Ui.NotSet"),
        OutType.Macro => Loc.Get("Ui.Macro"),
        OutType.Button => Names.Of(binding.control, output),
        _ when settings.control == DS4Controls.None => Loc.Get("Ui.NotSet"),
        _ => Names.Of(Global.defaultButtonMapping[(int)settings.control], output),
    };

    private static void SetAccent(Button button, bool on)
    {
        if (on) button.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        else button.ClearValue(StyleProperty);
    }

    // ---- Выбор ----

    private void Pick(X360Controls control)
    {
        if (!Binding.IsShift() && control == Global.defaultButtonMapping[(int)settings.control])
        {
            Binding.outputType = OutType.Default;
        }
        else
        {
            Binding.outputType = OutType.Button;
            Binding.control = control;
        }
        Close(true);
    }

    private void PickDefault()
    {
        Binding.outputType = OutType.Default;
        if (!Binding.IsShift()) Binding.control = Global.defaultButtonMapping[(int)settings.control];
        Refresh();
    }

    private void PickUnbound()
    {
        Binding.outputType = OutType.Button;
        Binding.control = X360Controls.Unbound;
        Refresh();
    }

    private void PickKey(int key)
    {
        Binding.outputType = OutType.Key;
        Binding.outkey = key;
        Close(true);
    }

    private async Task RecordMacroAsync()
    {
        bool shift = Binding.IsShift();
        if (!await App.Current.Window.ShowEditorAsync(new MacroView(device, settings, shift))) return;
        model.PrepareSaveMacro(Binding, shift);
        Binding.HasScanCode = (shift ? settings.shiftKeyType : settings.keyType).HasFlag(DS4KeyType.ScanCode);
        Close(true);
    }

    private void SetCapturing(bool on)
    {
        capturing = on;
        capture.Content = Loc.Get(on ? "Ui.PressKey" : "Ui.OtherKey");
    }

    private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (!capturing) return;
        e.Handled = true;
        int key = KeyInput.Code(e);
        if (key == 0) return;
        SetCapturing(false);
        PickKey(key);
    }

    // ---- Вибрация ----

    private void ToggleRumble(Button button)
    {
        if (model.RumbleActive)
        {
            StopRumble();
        }
        else if (device < ControlService.CURRENT_DS4_CONTROLLER_LIMIT && Host.Hub.DS4Controllers[device] is not null)
        {
            model.RumbleActive = true;
            SendRumble();
        }
        else
        {
            App.Current.Window.ShowNotice("", Loc.Get("Ui.ConnectedOnly"));
        }
        button.Content = Loc.Get(model.RumbleActive ? "StopText" : "Ui.ExtraCheckStart");
    }

    private void SendRumble()
    {
        if (Host.Hub.DS4Controllers[device] is not { } pad) return;
        byte heavy = (byte)Binding.HeavyRumble, light = (byte)Binding.LightRumble;
        if (Global.InverseRumbleMotors[device]) pad.setRumble(heavy, light);
        else pad.setRumble(light, heavy);
    }

    private void StopRumble()
    {
        if (!model.RumbleActive) return;
        model.RumbleActive = false;
        Host.Hub.DS4Controllers[device]?.setRumble(0, 0);
    }

    protected override void OnClosing(bool save)
    {
        StopRumble();
        Lightbar.EndPreview(device);
        if (!save) return;

        model.WriteBinds();
        if (model.CurrentOutBind.LightbarMacro.Macro.Count == 0)
        {
            // Ядро пустую последовательность не записывает, и прежняя осталась бы в профиле.
            settings.LightbarMacroString = "";
            settings.LightbarMacro = null;
        }
    }
}
