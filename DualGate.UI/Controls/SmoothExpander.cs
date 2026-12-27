using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace DualGate.Controls;

/// <summary>
/// Expander, у которого плавно меняется сама высота. Обычный сдвигает только содержимое,
/// а всё, что ниже, перескакивает на новое место за один кадр. Наследовать нельзя: класс, которого нет в разметке,
/// WinUI не узнаёт и роняет программу на стиле Expander.
/// </summary>
public sealed partial class SmoothExpander : Expander
{
    private static readonly Duration Time = TimeSpan.FromMilliseconds(220);

    private Border clip;
    private FrameworkElement content, chevron;
    private Storyboard running;

    public SmoothExpander()
    {
        RegisterPropertyChangedCallback(IsExpandedProperty, (_, _) =>
        {
            if (IsExpanded && !CanExpand)
            {
                blocked = true;
                IsExpanded = false;
                blocked = false;
                // Кнопка заголовка своё нажатие запомнила: без этого следующий щелчок пропал бы.
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (Find(this, "ExpanderHeader") is ToggleButton header) header.IsChecked = IsExpanded;
                });
                return;
            }
            if (blocked) return;
            Animate();
            PlaceChevron();
        });
        Loaded += (_, _) => PlaceChevron();
    }

    public static readonly DependencyProperty CanExpandProperty = DependencyProperty.Register(nameof(CanExpand), typeof(bool),
        typeof(SmoothExpander), new PropertyMetadata(true, (d, _) => ((SmoothExpander)d).PlaceChevron()));

    /// <summary>Можно ли раскрыть. Если нельзя, нажатие на заголовок ничего не делает, а стрелка бледная.</summary>
    public bool CanExpand { get => (bool)GetValue(CanExpandProperty); set => SetValue(CanExpandProperty, value); }

    private bool blocked;

    /// <summary>Стрелка нарисована на пиксель выше середины, а перевёрнутая — на пиксель ниже: сдвигаем обратно.</summary>
    private void PlaceChevron()
    {
        chevron ??= Find(this, "ExpandCollapseChevronBorder");
        if (chevron is null) return;
        chevron.Opacity = CanExpand ? 1 : 0.35;
        var margin = chevron.Margin;
        chevron.Margin = new Thickness(margin.Left, IsExpanded ? 0 : 2, margin.Right, IsExpanded ? 2 : 0);
    }

    private static FrameworkElement Find(DependencyObject root, string name)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement element && element.Name == name) return element;
            if (Find(child, name) is { } found) return found;
        }
        return null;
    }

    protected override void OnApplyTemplate()
    {
        clip = GetTemplateChild("ExpanderContentClip") as Border;
        content = GetTemplateChild("ExpanderContent") as FrameworkElement;
        if (clip is not null && content is not null)
        {
            // Свои анимации шаблона отключаем: они спорили бы с нашей.
            var states = VisualStateManager.GetVisualStateGroups((FrameworkElement)VisualTreeHelper.GetChild(this, 0)).SelectMany(g => g.States);
            foreach (var state in states.Where(s => s.Name is "ExpandDown" or "CollapseUp"))
                state.Storyboard = null;
            content.Visibility = IsExpanded ? Visibility.Visible : Visibility.Collapsed;
        }
        base.OnApplyTemplate();
    }

    private void Animate()
    {
        if (clip is null || content is null) return;

        bool expand = IsExpanded;
        double from = content.Visibility == Visibility.Visible ? clip.ActualHeight : 0;
        running?.Stop();
        content.Visibility = Visibility.Visible;

        double to = 0;
        if (expand)
        {
            clip.Height = double.NaN;
            clip.Measure(new Windows.Foundation.Size(ActualWidth, double.PositiveInfinity));
            to = clip.DesiredSize.Height;
        }

        var animation = new DoubleAnimation
        {
            From = from,
            To = to,
            Duration = Time,
            EnableDependentAnimation = true,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
        };
        Storyboard.SetTarget(animation, clip);
        Storyboard.SetTargetProperty(animation, "Height");
        var story = new Storyboard { Children = { animation } };
        story.Completed += (_, _) =>
        {
            if (running != story) return;
            running = null;
            story.Stop(); // высота снова по содержимому
            if (!expand) content.Visibility = Visibility.Collapsed;
        };
        running = story;
        story.Begin();
    }

    // ---- Карточка ----

    private readonly string title;
    private readonly TextBlock note = new()
    {
        Style = (Style)Application.Current.Resources["SecondaryTextStyle"],
        TextTrimming = TextTrimming.CharacterEllipsis,
        Visibility = Visibility.Collapsed,
    };

    /// <summary>Раскрывающаяся карточка настройки: значок, заголовок, пояснение под ним и элемент справа.</summary>
    public SmoothExpander(string glyph, string title, FrameworkElement right) : this()
    {
        this.title = title;
        MinHeight = 64;
        CornerRadius = new CornerRadius(8); // как у обычных карточек
        HorizontalAlignment = HorizontalAlignment.Stretch;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        AutomationProperties.SetName(this, title);

        var header = new Grid { ColumnSpacing = 16 };
        FrameworkElement[] parts =
        [
            new FontIcon { Glyph = glyph, FontSize = 18 },
            new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { new TextBlock { Text = title }, note } },
            right,
        ];
        for (int i = 0; i < parts.Length; i++)
        {
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = i == 1 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            if (parts[i] is not { } part) continue;
            Grid.SetColumn(part, i);
            header.Children.Add(part);
        }
        Header = header;
    }

    /// <summary>Вторая строка: что сейчас выбрано.</summary>
    public string Note
    {
        set
        {
            note.Text = value;
            note.Visibility = Visibility.Visible;
            ToolTipService.SetToolTip(note, value);
            AutomationProperties.SetName(this, $"{title}: {value}");
        }
    }
}
