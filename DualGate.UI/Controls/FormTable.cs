using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace DualGate.Controls;

/// <summary>
/// Одинаковые настройки двух частей рядом: слева подпись, справа по полю на каждую часть (L2 и R2).
/// Каждую часть заполняет своя форма с <see cref="Form.Table"/>; строки с одной подписью в одном разделе общие.
/// </summary>
public sealed class FormTable(params string[] titles)
{
    private const double FieldWidth = 200;

    /// <summary>Карточка со своей шапкой. Пропадает вместе с последней видимой строкой.</summary>
    public sealed class Section
    {
        internal readonly StackPanel Panel = new() { Spacing = 4 };
        internal readonly Dictionary<string, Grid> Rows = [];
        internal Grid Header;
        internal Border Card;

        internal void Update() => Card.Visibility = Rows.Values.Any(r => r.Visibility == Visibility.Visible) ? Visibility.Visible : Visibility.Collapsed;
    }

    private readonly Dictionary<string, Section> sections = [];
    private readonly StackPanel root = new() { Spacing = 12, VerticalAlignment = VerticalAlignment.Top };

    public FrameworkElement Root => root;

    /// <summary>Раздел с таким заголовком; части, назвавшие один заголовок, попадают в один раздел.</summary>
    public Section GetSection(string title = "")
    {
        if (sections.TryGetValue(title, out var section)) return section;
        sections[title] = section = new Section();
        section.Card = new Border { Style = (Style)Application.Current.Resources["CardStyle"], Child = section.Panel };
        section.Header = NewRow(section, title);
        if (title.Length > 0) ((TextBlock)section.Header.Children[0]).Style = Strong;
        for (int i = 0; i < titles.Length; i++)
        {
            var text = new TextBlock { Text = titles[i], Style = Strong, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            Grid.SetColumn(text, i + 1);
            section.Header.Children.Add(text);
        }
        root.Children.Add(section.Card);
        return section;
    }

    private static Style Strong => (Style)Application.Current.Resources["BodyStrongTextBlockStyle"];

    /// <summary>Ставит элемент в шапку раздела без заголовка, над подписями.</summary>
    public void PutCorner(FrameworkElement element) => GetSection().Header.Children.Add(element);

    /// <summary>Ставит элемент справа внизу раздела без заголовка. Звать, когда все строки уже есть.</summary>
    public void PutBottom(FrameworkElement element)
    {
        element.HorizontalAlignment = HorizontalAlignment.Right;
        element.Margin = new Thickness(0, 4, 0, 4);
        GetSection().Panel.Children.Add(element);
    }

    private Grid NewRow(Section section, string label)
    {
        var row = new Grid { MinHeight = 40, ColumnSpacing = 12 };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        foreach (string _ in titles) row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(FieldWidth) });
        row.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
        section.Panel.Children.Add(row);
        return row;
    }

    /// <summary>Ставит элемент в столбец своей части и отдаёт строку.</summary>
    public Grid Put(Section section, string label, Control control, int column)
    {
        if (!section.Rows.TryGetValue(label, out var row)) section.Rows[label] = row = NewRow(section, label);
        control.Width = double.NaN;
        control.HorizontalAlignment = HorizontalAlignment.Stretch;
        control.VerticalAlignment = VerticalAlignment.Center;
        if (string.IsNullOrEmpty(AutomationProperties.GetName(control))) AutomationProperties.SetName(control, $"{titles[column]}: {label}");
        Grid.SetColumn(control, column + 1);
        row.Children.Add(control);
        return row;
    }

    /// <summary>Строка видна, пока она нужна хотя бы одной части; у другой поле тогда недоступно.</summary>
    public static void Show(Section section, Grid row, Control control, bool needed)
    {
        control.IsEnabled = needed;
        row.Visibility = row.Children.OfType<Control>().Any(c => c.IsEnabled) ? Visibility.Visible : Visibility.Collapsed;
        section.Update();
    }
}
