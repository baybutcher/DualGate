using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace DualGate.Controls;

/// <summary>Карточка настройки в стиле Windows 11: иконка, заголовок, пояснение и элемент справа.</summary>
public sealed partial class SettingCard : ContentControl
{
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(
        nameof(Glyph), typeof(string), typeof(SettingCard), new PropertyMetadata("", OnTextChanged));

    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(
        nameof(Icon), typeof(IconElement), typeof(SettingCard), new PropertyMetadata(null));

    public static readonly DependencyProperty HeaderProperty = DependencyProperty.Register(
        nameof(Header), typeof(string), typeof(SettingCard), new PropertyMetadata(""));

    public static readonly DependencyProperty DescriptionProperty = DependencyProperty.Register(
        nameof(Description), typeof(string), typeof(SettingCard), new PropertyMetadata("", OnTextChanged));

    public static readonly DependencyProperty GlyphVisibilityProperty = DependencyProperty.Register(
        nameof(GlyphVisibility), typeof(Visibility), typeof(SettingCard), new PropertyMetadata(Visibility.Collapsed));

    public static readonly DependencyProperty DescriptionVisibilityProperty = DependencyProperty.Register(
        nameof(DescriptionVisibility), typeof(Visibility), typeof(SettingCard), new PropertyMetadata(Visibility.Collapsed));

    public static readonly DependencyProperty DescriptionWrappingProperty = DependencyProperty.Register(
        nameof(DescriptionWrapping), typeof(TextWrapping), typeof(SettingCard), new PropertyMetadata(TextWrapping.Wrap));

    /// <summary>NoWrap — длинное пояснение (путь к файлу) обрезается, а не делает карточку выше.</summary>
    public TextWrapping DescriptionWrapping { get => (TextWrapping)GetValue(DescriptionWrappingProperty); set => SetValue(DescriptionWrappingProperty, value); }

    /// <summary>Символ Segoe Fluent Icons или имя своего значка из <see cref="PadIcon"/>.</summary>
    public string Glyph { get => (string)GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }
    public string Header { get => (string)GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }
    public string Description { get => (string)GetValue(DescriptionProperty); set => SetValue(DescriptionProperty, value); }
    public IconElement Icon => (IconElement)GetValue(IconProperty);
    public Visibility GlyphVisibility => (Visibility)GetValue(GlyphVisibilityProperty);
    public Visibility DescriptionVisibility => (Visibility)GetValue(DescriptionVisibilityProperty);

    public SettingCard()
    {
        IsTabStop = false;

        // Экранный диктор должен читать название настройки, а не просто «переключатель».
        Loaded += (_, _) =>
        {
            if (Content is Control control && string.IsNullOrEmpty(AutomationProperties.GetName(control)) && control is not Button)
                AutomationProperties.SetName(control, Header);
        };
    }

    private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var target = e.Property == GlyphProperty ? GlyphVisibilityProperty : DescriptionVisibilityProperty;
        string text = (string)e.NewValue;
        d.SetValue(target, string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible);
        if (e.Property == GlyphProperty) d.SetValue(IconProperty, string.IsNullOrEmpty(text) ? null : PadIcon.Create(text, 18));
    }
}
