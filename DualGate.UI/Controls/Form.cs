using System.Globalization;
using System.Reflection;
using DualGate.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace DualGate.Controls;

/// <summary>
/// Строит страницы настроек по описанию: «подпись, свойство, границы». Модели старого проекта не умеют
/// INotifyPropertyChanged, поэтому после любой правки форма перечитывает все свои поля разом.
/// Ошибка в имени свойства — исключение при создании страницы, а не молчаливо неработающее поле.
/// </summary>
public sealed class Form(Func<object> source)
{
    /// <param name="model">Модель, которая не меняется, пока живёт форма.</param>
    public Form(object model) : this(() => model) { }

    // Источник, а не сама модель: редактор профиля живёт дольше открытого профиля.
    private object Model => source();

    private readonly List<Action> refreshers = [];
    private bool refreshing;
    private Panel current;
    private ToggleButton openColor;
    private SmoothExpander openCard;

    public StackPanel Root { get; } = new() { Spacing = 4 };

    /// <summary>Каждая строка — отдельная карточка, как в настройках программы. Группы тогда не нужны.</summary>
    public bool Cards { get; init; }

    /// <summary>Таблица, в столбец <see cref="Column"/> которой форма ставит свои поля. Числа в ней — поля со стрелками вместо ползунков.</summary>
    public FormTable Table { get; init; }
    public int Column { get; init; }
    private FormTable.Section section;
    private Func<bool> sectionVisible;

    /// <summary>Значок следующей карточки.</summary>
    public Form Icon(string glyph)
    {
        icon = glyph;
        return this;
    }

    private const double CardFieldWidth = 280;
    private const double SliderWidth = 220;

    /// <summary>
    /// Все поля одной ширины, числа — ползунком без поля ввода (поле остаётся там, где ползунком не попасть),
    /// заголовок карточки — внутри неё.
    /// </summary>
    public bool EqualFields
    {
        get => equalFields;
        set
        {
            equalFields = value;
            Root.Spacing = value && !Cards ? 12 : 4; // без заголовков между карточками, как в таблицах
        }
    }

    private bool equalFields;

    private string icon = "", note = "";

    /// <summary>Пояснение под заголовком следующей карточки или под подписью следующей строки. В таблице не показывается.</summary>
    public Form Note(string text)
    {
        note = text;
        return this;
    }

    /// <summary>Правка сделана через форму.</summary>
    public event Action Changed;

    // ---- Структура ----

    /// <summary>Новая карточка с заголовком. Следующие строки попадают в неё.</summary>
    public FrameworkElement Group(string titleKey = null, Func<bool> visible = null)
    {
        if (Table is not null)
        {
            section = Table.GetSection(titleKey is null ? "" : Loc.Get(titleKey));
            sectionVisible = visible;
            return Table.Root;
        }

        var rows = new StackPanel { Spacing = 4 };
        var block = new StackPanel();
        if (titleKey is not null)
        {
            var title = new TextBlock { Text = Loc.Get(titleKey), Style = Resource<Style>(EqualFields ? "BodyStrongTextBlockStyle" : "SectionStyle") };
            if (EqualFields) title.Margin = new Thickness(0, 6, 0, 6);
            (EqualFields ? rows : block).Children.Add(title);
        }
        block.Children.Add(new Border { Style = Resource<Style>("CardStyle"), Child = rows });
        Root.Children.Add(block);
        current = rows;
        VisibleWhen(block, visible);
        return block;
    }

    public T Add<T>(T element, Func<bool> visible = null) where T : FrameworkElement
    {
        (current ?? Root).Children.Add(element);
        VisibleWhen(element, visible);
        return element;
    }

    public void VisibleWhen(UIElement element, Func<bool> visible)
    {
        if (visible is not null)
            OnRefresh(() => element.Visibility = visible() ? Visibility.Visible : Visibility.Collapsed);
    }

    /// <summary>Действие выполняется сразу и после каждой правки.</summary>
    public void OnRefresh(Action action)
    {
        refreshers.Add(action);
        action();
    }

    /// <summary>Перечитывает модель, если её поменяли не через форму.</summary>
    public void Refresh()
    {
        if (refreshing) return;
        refreshing = true;
        try
        {
            foreach (var action in refreshers) action();
        }
        finally
        {
            refreshing = false;
        }
    }

    /// <summary>Строка «подпись слева, элемент справа».</summary>
    public FrameworkElement Row(string label, FrameworkElement control, Func<bool> visible = null, string tip = null)
    {
        if (Table is not null)
        {
            // У простой панели нет IsEnabled, поэтому её вкладываем в элемент, у которого он есть.
            var cell = control as Control ?? new ContentControl { Content = control, IsTabStop = false, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            if (cell != control) control.Width = double.NaN;
            var place = section ??= Table.GetSection();
            var row = Table.Put(place, label, cell, Column);
            if (tip is not null) ToolTipService.SetToolTip(row, tip);
            var group = sectionVisible;
            if (visible is not null || group is not null)
                OnRefresh(() => FormTable.Show(place, row, cell, group?.Invoke() != false && visible?.Invoke() != false));
            return row;
        }

        if (Cards)
        {
            var card = new SettingCard { Glyph = icon, Header = label, Description = note, Content = control };
            icon = note = "";
            if (string.IsNullOrEmpty(AutomationProperties.GetName(control))) AutomationProperties.SetName(control, label);
            if (tip is not null) ToolTipService.SetToolTip(card, tip);
            return Add(card, visible);
        }

        if (EqualFields && control is not ToggleSwitch) control.Width = SliderWidth;
        var grid = new Grid { MinHeight = 40, ColumnSpacing = 16 };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap } } };
        if (note.Length > 0) text.Children.Add(new TextBlock { Text = note, TextWrapping = TextWrapping.Wrap, Style = Resource<Style>("SecondaryTextStyle") });
        note = "";
        grid.Children.Add(text);
        control.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(control, 1);
        grid.Children.Add(control);
        if (string.IsNullOrEmpty(AutomationProperties.GetName(control))) AutomationProperties.SetName(control, label);
        if (tip is not null) ToolTipService.SetToolTip(grid, tip);
        return Add(grid, visible);
    }

    // ---- Поля ----

    /// <summary>Число: ползунок с полем, а при большом диапазоне, где ползунком не попасть, — только поле.</summary>
    /// <param name="range">Пределы, если они зависят от других полей. Только для поля в таблице.</param>
    public FrameworkElement Number(string key, string property, double min, double max, double step = 1, Func<bool> visible = null,
        Func<(int Min, int Max)> range = null)
    {
        var info = Find(property);
        if (Table is null && (max - min) / step <= 500)
        {
            if (EqualFields) return Slider(key, property, min, max, step, visible);
            var field = new SliderField { Minimum = min, Maximum = max, Step = step };
            OnRefresh(() =>
            {
                double value = Convert.ToDouble(info.GetValue(Model));
                if (Math.Abs(field.Value - value) > step / 1000) field.Value = value;
            });
            field.ValueChanged += value =>
            {
                if (!refreshing) Write(info, value);
            };
            return Row(Loc.Get(key), field, visible);
        }

        var box = new DigitsBox
        {
            Minimum = min,
            Maximum = max,
            SmallChange = step,
            LargeChange = step * 10,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline, // Compact всплывает отдельно и при прокрутке уезжает
            Width = EqualFields ? SliderWidth : 160,
            NumberFormatter = SliderField.Formatter(step, Table is null || step >= 1 ? 0 : 2),
        };
        OnRefresh(() =>
        {
            if (range is not null) (box.Minimum, box.Maximum) = range();
            double value = Convert.ToDouble(info.GetValue(Model));
            // Мёртвую зону ядро хранит в 1/255. Поле держит ровное число, иначе часть нажатий на стрелку ничего бы не меняла.
            double shown = Math.Round(value, SliderField.Digits(step));
            if (box.Value != shown) box.Value = shown;
        });
        box.ValueChanged += (_, e) =>
        {
            if (refreshing) return;
            if (double.IsNaN(e.NewValue)) Refresh(); // поле очистили — вернуть прежнее число
            else Write(info, e.NewValue);
        };
        return Row(Loc.Get(key), box, visible);
    }

    /// <summary>Ползунок и число рядом, без поля ввода.</summary>
    public FrameworkElement Slider(string key, string property, double min, double max, double step = 1, Func<bool> visible = null)
    {
        var info = Find(property);
        var slider = new Slider { Minimum = min, Maximum = max, StepFrequency = step, SmallChange = step, LargeChange = step * 10, IsThumbToolTipEnabled = false };
        int digits = SliderField.Digits(step);
        string format = digits == 0 ? "0.##" : "0." + new string('0', digits); // знаков всегда столько, сколько у шага: ширина не прыгает
        var number = new TextBlock { MinWidth = 36, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(slider, Loc.Get(key));
        OnRefresh(() =>
        {
            slider.Value = Convert.ToDouble(info.GetValue(Model));
            number.Text = Convert.ToDouble(info.GetValue(Model)).ToString(format, CultureInfo.InvariantCulture);
        });
        slider.ValueChanged += (_, e) =>
        {
            if (!refreshing) Write(info, Math.Round(e.NewValue, SliderField.Digits(step))); // без хвостов вроде 0,30000000000000004
        };
        slider.IsEnabledChanged += (_, _) => number.Opacity = slider.IsEnabled ? 1 : 0.4;
        var field = new Grid { ColumnSpacing = 12, Width = SliderWidth, Children = { slider, number } };
        field.ColumnDefinitions.Add(new ColumnDefinition());
        field.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(number, 1);
        return Row(Loc.Get(key), field, visible);
    }

    public FrameworkElement Toggle(string key, string property, Func<bool> visible = null, string tip = null)
    {
        var info = Find(property);
        if (Table is not null)
        {
            var field = SwitchField.Create();
            OnRefresh(() => field.IsChecked = (bool)info.GetValue(Model));
            field.Click += (_, _) => Write(info, field.IsChecked == true);
            return Row(Loc.Get(key), field, visible, tip);
        }
        var box = new ToggleSwitch { Style = Resource<Style>("CardToggleStyle") };
        if (!Cards || EqualFields) box.Margin = new Thickness(0, -4, -12, -4); // справа в самом переключателе 12 пустых точек, без них он вровень с полями
        OnRefresh(() => box.IsOn = (bool)info.GetValue(Model));
        box.Toggled += (_, _) =>
        {
            if (!refreshing) Write(info, box.IsOn);
        };
        return Row(Loc.Get(key), box, visible, tip);
    }

    private ComboBox ChoiceBox() => Cards || EqualFields
        ? new SteadyComboBox { Width = EqualFields ? SliderWidth : CardFieldWidth }
        : new SteadyComboBox { MinWidth = 180 };

    /// <summary>Список, в котором свойство хранит номер строки.</summary>
    public FrameworkElement Choice(string key, string property, IEnumerable<string> items, Func<bool> visible = null)
    {
        var info = Find(property);
        var box = ChoiceBox();
        foreach (string item in items) box.Items.Add(item);
        OnRefresh(() => box.SelectedIndex = Math.Clamp((int)info.GetValue(Model), -1, box.Items.Count - 1));
        box.SelectionChanged += (_, _) =>
        {
            if (!refreshing && box.SelectedIndex >= 0) Write(info, box.SelectedIndex);
        };
        return Row(Loc.Get(key), box, visible);
    }

    /// <summary>Список, за которым не одно свойство модели.</summary>
    public FrameworkElement Choice(string key, IEnumerable<string> items, Func<int> read, Action<int> write, Func<bool> visible = null)
    {
        var box = ChoiceBox();
        foreach (string item in items) box.Items.Add(item);
        OnRefresh(() => box.SelectedIndex = Math.Clamp(read(), -1, box.Items.Count - 1));
        box.SelectionChanged += (_, _) =>
        {
            if (refreshing || box.SelectedIndex < 0 || box.SelectedIndex == read()) return;
            write(box.SelectedIndex);
            AfterWrite();
        };
        return Row(Loc.Get(key), box, visible);
    }

    /// <summary>Список, в котором свойство хранит само значение (перечисление).</summary>
    public FrameworkElement Choice<T>(string key, string property, IEnumerable<(string Text, T Value)> items, Func<bool> visible = null)
    {
        var info = Find(property);
        var list = items.ToList();
        var box = ChoiceBox();
        foreach (var (text, _) in list) box.Items.Add(text);
        OnRefresh(() => box.SelectedIndex = list.FindIndex(i => Equals(i.Value, info.GetValue(Model))));
        box.SelectionChanged += (_, _) =>
        {
            if (!refreshing && box.SelectedIndex >= 0) Write(info, list[box.SelectedIndex].Value);
        };
        return Row(Loc.Get(key), box, visible);
    }

    /// <param name="button">Кнопка справа от поля.</param>
    public TextBox Text(string key, string property, Func<bool> visible = null, Button button = null)
    {
        var info = Find(property);
        var box = new TextBox { Width = Cards ? CardFieldWidth : 260 };
        OnRefresh(() => box.Text = (string)info.GetValue(Model) ?? "");
        box.LostFocus += (_, _) =>
        {
            if (box.Text != ((string)info.GetValue(Model) ?? "")) Write(info, box.Text);
        };
        if (button is null)
        {
            Row(Loc.Get(key), box, visible);
            return box;
        }
        AutomationProperties.SetName(box, Loc.Get(key));
        var field = new Grid { ColumnSpacing = 4, Width = box.Width, Children = { box, button } };
        box.Width = double.NaN;
        field.ColumnDefinitions.Add(new ColumnDefinition());
        field.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(button, 1);
        Row(Loc.Get(key), field, visible);
        return box;
    }

    /// <param name="textKey">Надпись на кнопке в таблице: там <paramref name="key"/> — подпись строки.</param>
    public Button Button(string key, Action click, Func<bool> visible = null, string textKey = null)
    {
        var button = new Button { Content = Loc.Get(textKey ?? key), Margin = new Thickness(0, 4, 0, 4) };
        button.Click += (_, _) => click();
        if (Table is not null)
        {
            Row(Loc.Get(key), button, visible);
            return button;
        }
        return Add(button, visible);
    }

    /// <summary>
    /// Кнопка со списком галочек. <paramref name="read"/> отдаёт отмеченные метки, <paramref name="write"/> получает новые.
    /// </summary>
    public FrameworkElement CheckList(string key, IReadOnlyList<(string Text, int Tag)> items, Func<ISet<int>> read,
        Action<ISet<int>, int> write, Func<bool> visible = null)
    {
        var panel = new StackPanel { Spacing = 0 };
        var boxes = new List<CheckBox>();
        foreach (var (text, tag) in items)
        {
            var box = new CheckBox { Content = text, Tag = tag };
            box.Click += (_, _) =>
            {
                write(boxes.Where(b => b.IsChecked == true).Select(b => (int)b.Tag).ToHashSet(), tag);
                AfterWrite();
            };
            boxes.Add(box);
            panel.Children.Add(box);
        }

        var label = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
        var button = new DropDownButton
        {
            Content = label,
            MaxWidth = 320,
            HorizontalContentAlignment = EqualFields ? HorizontalAlignment.Stretch : HorizontalAlignment.Center,
            Flyout = new Flyout { Content = new ScrollViewer { Content = panel, MaxHeight = 420, Padding = new Thickness(0, 0, 16, 0) } },
        };
        OnRefresh(() =>
        {
            var on = read();
            foreach (var box in boxes) box.IsChecked = on.Contains((int)box.Tag);
            string names = string.Join(", ", items.Where(i => on.Contains(i.Tag)).Select(i => i.Text));
            label.Text = names.Length > 0 ? names : Loc.Get("None");
        });
        return Row(Loc.Get(key), button, visible);
    }

    /// <summary>Образец цвета, по нажатию под строкой раскрывается выбор. Открыт всегда только один.</summary>
    public FrameworkElement Color(string key, Func<Windows.UI.Color> read, Action<Windows.UI.Color> write, Func<bool> visible = null,
        Action opened = null, Action closed = null)
    {
        var brush = new SolidColorBrush();
        var sample = new Border { Width = 36, Height = 18, CornerRadius = new CornerRadius(4), Background = brush };
        if (Cards) return ColorCard(key, brush, sample, read, write, visible, opened, closed);

        var arrow = new FontIcon { Glyph = "\uE70D", FontSize = 10 };
        var button = new ToggleButton
        {
            Style = Resource<Style>("ColorToggleStyle"),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        var face = new Grid { ColumnSpacing = 10, Children = { sample, arrow } };
        face.ColumnDefinitions.Add(new ColumnDefinition());
        face.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(arrow, 1);
        if (EqualFields) sample.Width = double.NaN;
        button.Content = face;
        foreach (string state in new[] { "", "PointerOver", "Pressed" })
        {
            button.Resources["ToggleButtonBackgroundChecked" + state] = ThemeBrush.Get("ControlFillColorSecondaryBrush");
            button.Resources["ToggleButtonForegroundChecked" + state] = ThemeBrush.Get("TextFillColorPrimaryBrush");
            button.Resources["ToggleButtonBorderBrushChecked" + state] = ThemeBrush.Get("ControlStrokeColorDefaultBrush");
        }
        var picker = new ColorPanel { Margin = new Thickness(0, 4, 0, 12), Visibility = Visibility.Collapsed };

        OnRefresh(() =>
        {
            brush.Color = read();
            if (visible?.Invoke() == false) button.IsChecked = false;
        });
        button.Checked += (_, _) =>
        {
            if (openColor is not null) openColor.IsChecked = false;
            openColor = button;
            picker.Color = read();
            picker.Visibility = Visibility.Visible;
            arrow.Glyph = "\uE70E";
            opened?.Invoke();
        };
        button.Unchecked += (_, _) =>
        {
            openColor = null;
            picker.Flush(); // иначе последний цвет придёт уже после закрытия
            picker.Visibility = Visibility.Collapsed;
            arrow.Glyph = "\uE70D";
            closed?.Invoke();
        };
        button.Unloaded += (_, _) => button.IsChecked = false;
        picker.Picked += color =>
        {
            write(color);
            AfterWrite(); // другой цвет может брать этот, пока не задан свой
        };

        var row = Row(Loc.Get(key), button);
        (current ?? Root).Children.Remove(row);
        return Add(new StackPanel { Children = { row, picker } }, visible);
    }

    private SmoothExpander ColorCard(string key, SolidColorBrush brush, Border sample, Func<Windows.UI.Color> read, Action<Windows.UI.Color> write,
        Func<bool> visible, Action opened, Action closed)
    {
        var picker = new ColorPanel();
        sample.VerticalAlignment = VerticalAlignment.Center;
        var card = new SmoothExpander(icon, Loc.Get(key), sample) { Content = picker };
        icon = "";
        OnRefresh(() =>
        {
            brush.Color = read();
            if (visible?.Invoke() == false) card.IsExpanded = false;
        });
        bool open = false;
        card.RegisterPropertyChangedCallback(Expander.IsExpandedProperty, (_, _) =>
        {
            if (open == card.IsExpanded) return;
            open = card.IsExpanded;
            if (open)
            {
                if (openCard is not null) openCard.IsExpanded = false;
                openCard = card;
                picker.Color = read();
                opened?.Invoke();
            }
            else
            {
                if (openCard == card) openCard = null;
                picker.Flush(); // иначе последний цвет придёт уже после закрытия
                closed?.Invoke();
            }
        });
        card.Unloaded += (_, _) => card.IsExpanded = false;
        picker.Picked += color =>
        {
            write(color);
            AfterWrite();
        };
        return Add(card, visible);
    }

    // ---- Внутреннее ----

    private void Write(PropertyInfo info, object value)
    {
        var type = info.PropertyType;
        info.SetValue(Model, type.IsEnum || type.IsInstanceOfType(value) ? value : Convert.ChangeType(value, type));
        AfterWrite();
    }

    private void AfterWrite()
    {
        Refresh();
        Changed?.Invoke();
    }

    private PropertyInfo Find(string name) => Model.GetType().GetProperty(name)
        ?? throw new ArgumentException($"{Model.GetType().Name}.{name}");

    private static T Resource<T>(string key) => (T)Application.Current.Resources[key];
}
