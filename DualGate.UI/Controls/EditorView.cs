using DualGate.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DualGate.Controls;

/// <summary>
/// Редактор поверх главного окна: профиль, назначение кнопки, макрос. Редакторы вкладываются друг в друга,
/// виден верхний. Показывает их <c>MainWindow.ShowEditorAsync</c>.
/// </summary>
public abstract partial class EditorView : UserControl
{
    private TaskCompletionSource<bool> completion = new();

    /// <summary>Завершается, когда редактор закрыт. true — сохранить.</summary>
    public Task<bool> Completion => completion.Task;

    /// <summary>Готовит тот же редактор к новому показу.</summary>
    protected void Reopen() => completion = new();

    protected void Close(bool save)
    {
        if (completion.Task.IsCompleted) return;
        OnClosing(save);
        completion.TrySetResult(save);
    }

    private string windowTitle;

    /// <summary>Заголовок окна, пока редактор открыт; null — обычный.</summary>
    public string WindowTitle
    {
        get => windowTitle;
        protected set
        {
            windowTitle = value;
            TitleChanged?.Invoke();
        }
    }

    public event Action TitleChanged;

    /// <summary>Остановить таймеры и чтение контроллера.</summary>
    protected virtual void OnClosing(bool save) { }

    /// <summary>«Отмена» без вопросов.</summary>
    public void Cancel() => Close(false);

    /// <summary>Закрывают окно или нажали Esc: по умолчанию это «Отмена».</summary>
    public virtual Task RequestCloseAsync()
    {
        Close(false);
        return Task.CompletedTask;
    }

    /// <summary>Шапка: заголовок слева, кнопки справа.</summary>
    protected static Grid Header(FrameworkElement title, params Button[] buttons)
    {
        var grid = new Grid { Padding = new Thickness(20, 12, 20, 12), ColumnSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        title.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(title);
        foreach (var button in buttons)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(button, grid.ColumnDefinitions.Count - 1);
            grid.Children.Add(button);
        }
        return grid;
    }

    protected static TextBlock Title(string text) => new()
    {
        Text = text,
        Style = (Style)Application.Current.Resources["SubtitleTextBlockStyle"],
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    protected static Button Button(string key, Action click, bool accent = false)
    {
        var button = new Button { Content = Loc.Get(key), MinWidth = 96 };
        if (accent) button.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        button.Click += (_, _) => click();
        return button;
    }

    protected Button SaveButton() => Button("Save", () => Close(true), accent: true);
    protected Button CancelButton() => Button("Cancel", () => Close(false));

    /// <summary>Шапка сверху, остальное место — содержимому.</summary>
    protected static Grid Layout(FrameworkElement header, FrameworkElement body)
    {
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition());
        grid.Children.Add(header);
        Grid.SetRow(body, 1);
        grid.Children.Add(body);
        return grid;
    }

    /// <summary>Узкий редактор по центру окна вместе с шапкой: список слева, настройки справа.</summary>
    protected static Grid Narrow(Grid layout)
    {
        layout.MaxWidth = 840; // 800 и отступы по краям
        return layout;
    }

    /// <summary>Ширина правой колонки узкого редактора.</summary>
    protected const double SideWidth = 400;

    protected static ScrollViewer Scroll(FrameworkElement content)
    {
        content.MaxWidth = 800;
        content.Margin = new Thickness(20, 0, 20, 4); // ниже уже есть отступ окна, больший давал прокрутку пустого места
        // Без обёртки ScrollViewer сам центрирует содержимое с MaxWidth и промахивается вправо.
        return new ScrollViewer { Content = new Grid { Children = { content } } };
    }
}
