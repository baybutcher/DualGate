using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace DualGate.Controls;

/// <summary>
/// Кисть темы для элементов, собранных в коде. <c>Application.Current.Resources[...]</c> смотрит на тему Windows,
/// а не на выбранную в программе: при тёмной Windows и светлой программе текст выходил белым на белом.
/// </summary>
public static class ThemeBrush
{
    public static Brush Get(string key)
    {
        bool light = App.Current.Theme == ElementTheme.Default
            ? Application.Current.RequestedTheme == ApplicationTheme.Light
            : App.Current.Theme == ElementTheme.Light;
        return Find(Application.Current.Resources, key, light ? "Light" : "Default") ?? (Brush)Application.Current.Resources[key];
    }

    private static Brush Find(ResourceDictionary resources, string key, string theme)
    {
        if (resources.ThemeDictionaries.TryGetValue(theme, out object found) && found is ResourceDictionary colors
            && colors.TryGetValue(key, out object brush)) return brush as Brush;
        for (int i = resources.MergedDictionaries.Count - 1; i >= 0; i--)
            if (Find(resources.MergedDictionaries[i], key, theme) is { } inner) return inner;
        return null;
    }
}
