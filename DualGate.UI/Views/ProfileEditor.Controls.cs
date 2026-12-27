using DS4Windows;
using DS4Windows.InputDevices;
using DualGate.Controls;
using DualGate.Services;
using DS4WinWPF.DS4Forms.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using ControlGroup = DS4WinWPF.DS4Forms.ViewModels.PresetMenuHelper.ControlSelection;

namespace DualGate.Views;

/// <summary>Разделы «Управление» (рисунок и список назначений) и «Особые действия».</summary>
public sealed partial class ProfileEditor
{
    private readonly UiTimer readoutTimer;
    private Action refreshControls;
    private DS4Device listedFor; // для какого контроллера показан список кнопок

    // ---- Управление ----

    private FrameworkElement BuildControls()
    {
        var picture = new GamepadPicture { Model = pad };
        picture.MakeStatic(share: Controller is XboxDevice { HasShare: true });
        var image = new HotspotImage(GamepadPicture.StaticWidth, picture.StaticHeight, picture) { MaxWidth = 640, VerticalAlignment = VerticalAlignment.Center };
        var current = new TextBlock
        {
            MinHeight = 40,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
        };
        var stepped = new SteppedList();
        var list = stepped.List;
        list.Padding = new Thickness(12, 0, 16, 0);
        AutomationProperties.SetName(list, Loc.Get("Controls"));
        var rows = new Dictionary<DS4Controls, (ListViewItem Item, TextBlock Text)>();
        var buttons = new Dictionary<Button, DS4Controls>();

        foreach (var mapped in mapping.Mappings)
        {
            var text = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, Style = (Style)Application.Current.Resources["AccentCaptionStyle"] };
            var arrow = new FontIcon { Glyph = "\uE76C", FontSize = 11, Opacity = 0.7 };
            Grid.SetColumn(arrow, 1);
            var grid = new Grid { ColumnSpacing = 8, VerticalAlignment = VerticalAlignment.Center };
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = NameOf(mapped.Control), TextTrimming = TextTrimming.CharacterEllipsis, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] },
                    text,
                },
            });
            grid.Children.Add(arrow);
            var item = new ListViewItem { Content = grid, Tag = mapped.Control, Style = (Style)Application.Current.Resources["CardRowStyle"] };
            var control = mapped.Control;
            item.DoubleTapped += (_, _) => _ = BindAsync(mapping.ControlMap[control]);
            item.KeyDown += (_, e) =>
            {
                if (e.Key != Windows.System.VirtualKey.Enter) return;
                e.Handled = true;
                _ = BindAsync(mapping.ControlMap[control]);
            };
            AddPresetMenu(item, control);
            rows[mapped.Control] = (item, text);
        }
        // Кнопки, которых у контроллера нет, не показываем, если на них ничего не назначено.
        void ShowRows()
        {
            var visible = rows.Where(r => Has(Controller, r.Key) || IsAssigned(r.Key)).Select(r => r.Value.Item).ToList();
            if (list.Items.SequenceEqual(visible)) return;
            object selected = list.SelectedItem;
            list.Items.Clear();
            foreach (var item in visible) list.Items.Add(item);
            if (visible.Contains(selected)) list.SelectedItem = selected;
            stepped.Fit();
        }

        DS4Controls shown = DS4Controls.None;
        void ShowCurrent() => current.Text = shown == DS4Controls.None ? "" : $"{NameOf(shown)}: {Describe(mapping.ControlMap[shown])}";
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is not ListViewItem { Tag: DS4Controls chosen }) return;
            picture.Highlight(chosen);
            shown = chosen;
            ShowCurrent();
        };
        ModelRead += () =>
        {
            shown = DS4Controls.None;
            list.SelectedItem = null;
            picture.Highlight(DS4Controls.None);
        };
        void Highlight(DS4Controls control)
        {
            shown = control;
            ShowCurrent();
            if (!rows.TryGetValue(control, out var row) || !list.Items.Contains(row.Item)) return;
            list.SelectedItem = row.Item;
            list.ScrollIntoView(row.Item);
        }

        void Add(DS4Controls control)
        {
            var spot = picture.Spot(control);
            var button = image.Add(spot.X, spot.Y, spot.Width, spot.Height, NameOf(control), () => _ = BindAsync(mapping.ControlMap[control]));
            ToolTipService.SetToolTip(button, null); // назначение и так видно под рисунком
            AddPresetMenu(button, control);
            button.PointerEntered += (_, _) => Highlight(control);
            button.GotFocus += (_, _) => Highlight(control);
            buttons[button] = control;
        }

        // Сначала сам стик, потом его направления — они лежат поверх.
        foreach (var control in new[]
        {
            DS4Controls.Cross, DS4Controls.Circle, DS4Controls.Square, DS4Controls.Triangle, DS4Controls.L1, DS4Controls.R1, DS4Controls.L2, DS4Controls.R2,
            DS4Controls.Share, DS4Controls.Options, DS4Controls.PS, DS4Controls.TouchLeft, DS4Controls.TouchMulti, DS4Controls.TouchRight, DS4Controls.TouchUpper,
            DS4Controls.L3, DS4Controls.LYNeg, DS4Controls.LXPos, DS4Controls.LYPos, DS4Controls.LXNeg,
            DS4Controls.R3, DS4Controls.RYNeg, DS4Controls.RXPos, DS4Controls.RYPos, DS4Controls.RXNeg,
            DS4Controls.DpadUp, DS4Controls.DpadRight, DS4Controls.DpadDown, DS4Controls.DpadLeft,
        }.Where(control => pad.IsPlayStation() || !IsTouch(control))) Add(control);
        if (pad == PadModel.Switch || Controller is XboxDevice { HasShare: true }) Add(DS4Controls.Capture);
        if (pad is PadModel.DualSense or PadModel.DualSenseEdge) Add(DS4Controls.Mute);
        if (pad == PadModel.DualSenseEdge)
            foreach (var control in new[] { DS4Controls.BLP, DS4Controls.BRP, DS4Controls.FnL, DS4Controls.FnR }) Add(control);

        refreshControls = () =>
        {
            ShowRows();
            ShowCurrent();
            foreach (var (control, row) in rows)
            {
                string text = Describe(mapping.ControlMap[control]);
                if (row.Text.Text == text) continue;
                row.Text.Text = text;
                AutomationProperties.SetName(row.Item, $"{NameOf(control)}: {text}");
            }
            foreach (var (button, control) in buttons)
            {
                string name = $"{NameOf(control)}: {Describe(mapping.ControlMap[control])}";
                if (AutomationProperties.GetName(button) != name) AutomationProperties.SetName(button, name);
            }
        };

        var form = NewForm();
        form.Group();
        form.Toggle("Ui.UseReadout", nameof(settings.UseControllerReadout));
        form.OnRefresh(refreshControls);

        var body = new Grid { Padding = new Thickness(20, 0, 20, 20), ColumnSpacing = 12 };
        body.ColumnDefinitions.Add(new ColumnDefinition());
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });
        var left = new Grid { RowSpacing = 4 };
        left.RowDefinitions.Add(new RowDefinition());
        left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        left.Children.Add(Panel("Ui.PadMap", "Ui.PadMapHint", new Thickness(16, 0, 16, 8), image, current));
        Grid.SetRow(form.Root, 1);
        left.Children.Add(form.Root);
        body.Children.Add(left);
        var mappings = Panel("Ui.Mappings", "Ui.MappingsHint", new Thickness(0, 0, 0, 14), stepped);
        Grid.SetColumn(mappings, 1);
        body.Children.Add(mappings);
        return body;
    }

    private bool IsAssigned(DS4Controls control)
    {
        var setting = Global.GetDS4CSetting(device, control);
        return setting.actionType != DS4ControlSettings.ActionType.Default || setting.shiftActionType != DS4ControlSettings.ActionType.Default;
    }

    private static bool IsTouch(DS4Controls control) => control is DS4Controls.TouchLeft or DS4Controls.TouchRight or DS4Controls.TouchMulti
        or DS4Controls.TouchUpper or DS4Controls.TouchStarted or DS4Controls.TouchEnded;

    private static bool IsGyro(DS4Controls control) => control is DS4Controls.GyroXPos or DS4Controls.GyroXNeg or DS4Controls.GyroZPos or DS4Controls.GyroZNeg
        or DS4Controls.GyroSwipeLeft or DS4Controls.GyroSwipeRight or DS4Controls.GyroSwipeUp or DS4Controls.GyroSwipeDown;

    /// <summary>Есть ли такая кнопка у контроллера. Без контроллера считаем, что это DualShock 4.</summary>
    private static bool Has(DS4Device controller, DS4Controls control)
    {
        var type = controller?.DeviceType ?? InputDeviceType.DS4;
        bool joyCon = type is InputDeviceType.JoyConL or InputDeviceType.JoyConR or InputDeviceType.JoyConGrip;
        return control switch
        {
            DS4Controls.Mute => type == InputDeviceType.DualSense,
            DS4Controls.FnL or DS4Controls.FnR or DS4Controls.BLP or DS4Controls.BRP => controller is not null && PadModels.For(controller) == PadModel.DualSenseEdge,
            DS4Controls.Capture => joyCon || type == InputDeviceType.SwitchPro || controller is XboxDevice { HasShare: true },
            _ when type == InputDeviceType.Xbox && (IsTouch(control) || IsGyro(control)) => false,
            DS4Controls.SideL or DS4Controls.SideR => joyCon,
            DS4Controls.TouchLeft or DS4Controls.TouchRight or DS4Controls.TouchMulti or DS4Controls.TouchUpper
                or DS4Controls.SwipeUp or DS4Controls.SwipeDown or DS4Controls.SwipeLeft or DS4Controls.SwipeRight => type is InputDeviceType.DS4 or InputDeviceType.DualSense,
            _ => true,
        };
    }

    /// <summary>Карточка с заголовком во всю высоту. Место получает первый элемент, остальные прижаты к низу.</summary>
    private static Border Panel(string title, string hint, Thickness padding, params FrameworkElement[] parts)
    {
        var grid = new Grid();
        void Put(FrameworkElement element, GridLength height)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = height });
            Grid.SetRow(element, grid.RowDefinitions.Count - 1);
            grid.Children.Add(element);
        }
        Put(new StackPanel
        {
            Margin = new Thickness(16, 12, 16, 12),
            Spacing = 2,
            Children = { new TextBlock { Text = Loc.Get(title), Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"], FontSize = 16 }, Note(Loc.Get(hint)) },
        }, GridLength.Auto);
        for (int i = 0; i < parts.Length; i++)
        {
            parts[i].Margin = new Thickness(padding.Left, 0, padding.Right, i == parts.Length - 1 ? padding.Bottom : 0);
            Put(parts[i], i == 0 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto);
        }
        return new Border { Style = (Style)Application.Current.Resources["CardStyle"], Padding = new Thickness(0), Child = grid };
    }

    private static Style Secondary => (Style)Application.Current.Resources["SecondaryTextStyle"];

    // Меню создаётся по щелчку: полсотни заранее готовых заметно задерживали открытие редактора.
    private void AddPresetMenu(FrameworkElement element, DS4Controls control) => element.ContextRequested += (_, e) =>
    {
        var menu = PresetMenu(control);
        e.Handled = true;
        if (e.TryGetPosition(element, out var point)) menu.ShowAt(element, point);
        else menu.ShowAt(element);
    };

    /// <summary>Меню кнопки, а у крестовины, стиков и кнопок действий ещё и готовые наборы на всю группу.</summary>
    private MenuFlyout PresetMenu(DS4Controls control)
    {
        var helper = settings.PresetMenuUtil;
        var group = helper.PresetTagIndex(control);
        var flyout = new MenuFlyout();
        void Single(string key, Action click)
        {
            var item = new MenuFlyoutItem { Text = Loc.Get(key) };
            item.Click += (_, _) => click();
            flyout.Items.Add(item);
        }
        void Reset(bool unbound)
        {
            var setting = Global.GetDS4CSetting(device, control);
            setting.Reset();
            if (unbound)
            {
                setting.UpdateSettings(false, X360Controls.Unbound, null, DS4KeyType.None);
                Global.RefreshActionAlias(setting, false);
            }
            mapping.ControlMap[control].UpdateMappingName();
            AfterBinding();
        }
        Single("Ui.Assign", () => _ = BindAsync(mapping.ControlMap[control]));
        Single("Default", () => Reset(unbound: false));
        Single("Unbound", () => Reset(unbound: true));
        if (group == ControlGroup.None) return flyout;
        flyout.Items.Add(new MenuFlyoutSeparator());

        void Item(MenuFlyoutSubItem parent, string text, int tag, int variant)
        {
            var item = new MenuFlyoutItem { Text = text };
            item.Click += (_, _) =>
            {
                helper.SetHighlightControl(control);
                foreach (var changed in helper.ModifySettingWithPreset(tag, variant)) mapping.ControlMap[changed].UpdateMappingName();
                AfterBinding();
            };
            if (parent is null) flyout.Items.Add(item);
            else parent.Items.Add(item);
        }
        void Menu(string text, int tag, params string[] variants)
        {
            var sub = new MenuFlyoutSubItem { Text = text };
            for (int i = 0; i < variants.Length; i++) Item(sub, variants[i], tag, i);
            flyout.Items.Add(sub);
        }

        string normal = Loc.Get("Ui.PresetNormal"), rotate = Loc.Get("Ui.PresetRotate"), back = Loc.Get("Ui.PresetRotateBack");
        string[] axes = [normal, Loc.Get("Ui.PresetInverted"), Loc.Get("Ui.InvertX"), Loc.Get("Ui.InvertY"), rotate, back];
        string[] keys = [normal, rotate, back];

        flyout.Items.Add(new MenuFlyoutItem
        {
            Text = Loc.Format("Ui.AllAtOnce", Loc.Get(group switch
            {
                ControlGroup.DPad => "Ui.DPad",
                ControlGroup.LeftStick => "Ui.LeftStick",
                ControlGroup.RightStick => "Ui.RightStick",
                _ => "Ui.FaceButtons",
            })),
            IsEnabled = false,
        });
        Item(null, Loc.Get("Default"), 0, 0);
        Menu(Loc.Get("Ui.DPad"), 1, axes);
        Menu(Loc.Get("Ui.LeftStick"), 2, axes);
        Menu(Loc.Get("Ui.RightStick"), 3, axes);
        Menu(Loc.Get("Ui.FaceButtons"), 4, keys);
        Menu("WASD", 5, keys);
        Menu(Loc.Get("Ui.ArrowKeys"), 6, keys);
        Menu(Loc.Get("Ui.MouseButtons"), 7, axes);
        Item(null, Loc.Get("Unbound"), 8, 0);
        return flyout;
    }

    /// <summary>Режим «выбрать кнопку нажатием на контроллере».</summary>
    private void ReadPressedButton()
    {
        if (settings is null) return;
        if (listedFor != Controller)
        {
            listedFor = Controller;
            refreshControls?.Invoke();
        }
        if (settings is not { UseControllerReadout: true } || binding || Visibility == Visibility.Collapsed || !Window.IsActive) return;
        if (Controller is null || saving) return;
        var control = Host.Hub.GetActiveInputControl(settings.FuncDevNum);
        if (control != DS4Controls.None && mapping.ControlMap.TryGetValue(control, out var mapped)) _ = BindAsync(mapped);
    }

    // ---- Особые действия ----

    private FrameworkElement BuildActions()
    {
        var list = new StackPanel { Spacing = 4 };
        SpecialActionsListViewModel loaded = null;

        void Show()
        {
            loaded = actions;
            list.Children.Clear();
            foreach (var item in actions.ActionCol.OrderBy(a => a.ActionName, StringComparer.CurrentCultureIgnoreCase))
                list.Children.Add(ActionRow(item, Show));
            if (list.Children.Count == 0) list.Children.Add(Note(Loc.Get("Ui.ActionsEmpty")));
        }
        NewForm().OnRefresh(() => { if (loaded != actions) Show(); });

        var view = new Grid();
        view.RowDefinitions.Add(new RowDefinition());
        view.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(20, 12, 20, 20),
            Children =
            {
                Button("ExportSpecialActions", () => _ = ExportActionsAsync()),
                Button("NewAction", () => _ = EditActionAsync(null, Show)),
            },
        };
        Grid.SetRow(buttons, 1);
        view.Children.Add(Scroll(list));
        view.Children.Add(buttons);
        return view;
    }

    private Border ActionRow(SpecialActionItem item, Action show)
    {
        var active = new CheckBox { IsChecked = item.Active, MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(active, item.ActionName);
        active.Click += (_, _) =>
        {
            item.Active = active.IsChecked == true;
            actions.ExportEnabledActions();
            Global.CacheExtraProfileInfo(device);
            dirty = true;
        };

        var text = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = item.ActionName, TextTrimming = TextTrimming.CharacterEllipsis },
                new TextBlock { Text = $"{SpecialActionView.TypeText(item.SpecialAction)} · {SpecialActionView.TriggerText(item.SpecialAction)}", Style = Secondary, TextWrapping = TextWrapping.Wrap },
            },
        };

        Button Icon(string glyph, string key, Action click)
        {
            var button = new Button { Content = new FontIcon { Glyph = glyph, FontSize = 14 }, Style = (Style)Application.Current.Resources["IconButtonStyle"] };
            HotspotImage.SetName(button, Loc.Get(key));
            button.Click += (_, _) => click();
            return button;
        }

        var grid = new Grid { ColumnSpacing = 8 };
        void Put(FrameworkElement element, GridLength width)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
            Grid.SetColumn(element, grid.ColumnDefinitions.Count - 1);
            grid.Children.Add(element);
        }
        Put(active, GridLength.Auto);
        Put(text, new GridLength(1, GridUnitType.Star));
        Put(Icon("\uE70F", "Edit", () => _ = EditActionAsync(item, show)), GridLength.Auto);
        Put(Icon("\uE74D", "Delete", () => _ = DeleteActionAsync(item, show)), GridLength.Auto);
        return new Border { Style = (Style)Application.Current.Resources["CardStyle"], Child = grid };
    }

    private async Task EditActionAsync(SpecialActionItem item, Action show)
    {
        var editor = new SpecialActionView(device, item?.SpecialAction);
        if (!await Window.ShowEditorAsync(editor)) return;

        var saved = actions.CreateActionItem(Global.GetAction(editor.SavedName));
        if (item is null)
        {
            saved.Active = true;
            saved.Index = actions.ActionCol.Count;
            actions.ActionCol.Add(saved);
        }
        else
        {
            int index = actions.ActionCol.IndexOf(item);
            saved.Active = item.Active;
            saved.Index = item.Index;
            actions.ActionCol[index] = saved;
        }
        // Имя могло измениться, а профиль хранит действия по именам.
        actions.ExportEnabledActions();
        Global.CacheExtraProfileInfo(device);
        dirty = true;
        show();
    }

    private async Task DeleteActionAsync(SpecialActionItem item, Action show)
    {
        if (!await Dialogs.ConfirmAsync(Window.DialogOwner, Loc.Format("Ui.DeleteActionText", item.ActionName), Loc.Get("Delete"))) return;
        actions.RemoveAction(item);
        dirty = true;
        show();
    }

    private static async Task ExportActionsAsync()
    {
        string source = Path.Combine(Global.appdatapath, "Actions.xml");
        if (!File.Exists(source)) return;
        string target = await Dialogs.SaveFileAsync(Window.DialogOwner, "Actions", "DualGate Actions", ".xml");
        if (target is null) return;
        try
        {
            File.Copy(source, target, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await Dialogs.MessageAsync(Window.DialogOwner, ex.Message);
        }
    }
}
