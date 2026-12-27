using System.Globalization;
using System.Reflection;
using System.Resources;
using System.Runtime.Loader;
using DS4Windows;
using Microsoft.UI.Xaml.Markup;

namespace DualGate.Services;

/// <summary>
/// Строки интерфейса. Все переводы лежат в папке Lang: Core.resources.dll — из старого проекта,
/// DualGate.resources.dll — наши строки и исправления к старым (Translations\Strings.*.resx).
/// Порядок поиска: наш перевод, старый перевод, английский.
/// Ключ с приставкой "Resources:" берётся из второго словаря старого проекта.
/// </summary>
public static class Loc
{
    private const string ResourcesPrefix = "Resources:";

    // В оригинале шведский перевод назван кодом северносаамского, а индонезийский — трёхбуквенным.
    // У нас они под своими кодами, старые встречаются только в прежних настройках.
    private const string NorthernSami = "se", Swedish = "sv", OldIndonesian = "idn", Indonesian = "id";

    private static readonly Assembly Core = typeof(Global).Assembly;
    private static readonly Assembly Ui = typeof(Loc).Assembly;
    private static readonly ResourceManager Own = new("DualGate.Translations.Strings", Ui);
    private static readonly ResourceManager Strings = new("DS4WinWPF.Translations.Strings", Core);
    private static readonly ResourceManager Resources = new("DS4WinWPF.Properties.Resources", Core);

    public static readonly string LanguageFolder = Path.Combine(AppContext.BaseDirectory, Global.PROBING_PATH);

    public static CultureInfo Culture { get; private set; } = CultureInfo.InvariantCulture;

    /// <summary>Наш перевод на текущий язык. null — его нет, берём старый.</summary>
    private static ResourceSet ownTranslation;

    /// <summary>Язык Windows, если для него есть перевод; иначе английский.</summary>
    public static string SystemLanguage
    {
        get
        {
            var system = CultureInfo.InstalledUICulture;
            var languages = AvailableLanguages();
            var match = languages.Find(l => l.Name == system.Name)
                ?? languages.Find(l => l.Name.Split('-')[0] == system.TwoLetterISOLanguageName);
            return match?.Name ?? "";
        }
    }

    public static bool IsRightToLeft => Culture.TextInfo.IsRightToLeft;

    /// <summary>Учит .NET искать сборки переводов в Lang\язык. Вызывать до первого обращения к строкам.</summary>
    public static void Initialize() => AssemblyLoadContext.Default.Resolving += (context, name) =>
    {
        if (string.IsNullOrEmpty(name.CultureName)) return null;
        if (name.Name != Core.GetName().Name + ".resources" && name.Name != Ui.GetName().Name + ".resources") return null;
        string file = Path.Combine(LanguageFolder, name.CultureName, name.Name + ".dll");
        return File.Exists(file) ? context.LoadFromAssemblyPath(file) : null;
    };

    /// <summary>
    /// Для чисел на экране: дробная часть всегда через точку. Самому потоку такой формат давать нельзя:
    /// ядро по его культуре читает кривые и чувствительность из профилей, где уже могут быть запятые.
    /// </summary>
    public static CultureInfo Numbers { get; private set; } = CultureInfo.InvariantCulture;

    public static void SetLanguage(string name)
    {
        name = name switch { NorthernSami => Swedish, OldIndonesian => Indonesian, _ => name };
        try
        {
            Culture = CultureInfo.GetCultureInfo(name ?? "");
        }
        catch (CultureNotFoundException)
        {
            Culture = CultureInfo.InvariantCulture;
        }

        Numbers = (CultureInfo)Culture.Clone();
        Numbers.NumberFormat.NumberDecimalSeparator = ".";

        ownTranslation = null;
        for (var culture = Culture; ownTranslation is null && !culture.Equals(CultureInfo.InvariantCulture); culture = culture.Parent)
            ownTranslation = Own.GetResourceSet(culture, createIfNotExists: true, tryParents: false);

        // Сообщения ядра берут язык из текущего потока.
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = Culture;
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentUICulture = Culture;
    }

    public static string Get(string key)
    {
        if (ownTranslation?.GetString(key) is { } own) return own;

        string text = key.StartsWith(ResourcesPrefix, StringComparison.Ordinal)
            ? Resources.GetString(key[ResourcesPrefix.Length..], Culture)
            : Strings.GetString(key, Culture);
        return text ?? Own.GetString(key, CultureInfo.InvariantCulture) ?? key;
    }

    public static string Format(string key, params object[] args) =>
        string.Format(Numbers, Get(key), args);

    /// <summary>Английский и все языки, для которых в папке Lang есть сборка перевода.</summary>
    // Первое чтение названий языков занимает до 400 мс, поэтому список собирается один раз и заранее.
    private static readonly Lazy<List<LanguageItem>> languages = new(FindLanguages);

    public static List<LanguageItem> AvailableLanguages() => languages.Value;

    private static List<LanguageItem> FindLanguages()
    {
        var result = new List<LanguageItem>();
        if (Directory.Exists(LanguageFolder))
        {
            foreach (string dir in Directory.GetDirectories(LanguageFolder))
            {
                if (!File.Exists(Path.Combine(dir, Ui.GetName().Name + ".resources.dll"))
                    && !File.Exists(Path.Combine(dir, Global.LANGUAGE_ASSEMBLY_NAME))) continue;
                if (Path.GetFileName(dir) == NorthernSami) continue;
                try
                {
                    var culture = CultureInfo.GetCultureInfo(Path.GetFileName(dir));
                    // «Українська», а не «Українська (Україна)»: страна нужна, только когда языков два.
                    var title = culture.Name is "uk-UA" or "hu-HU" ? culture.Parent : culture;
                    result.Add(new LanguageItem(culture.Name, culture.TextInfo.ToTitleCase(title.NativeName)));
                }
                catch (CultureNotFoundException) { }
            }
        }

        result.Sort((a, b) => string.Compare(a.Title, b.Title, StringComparison.CurrentCultureIgnoreCase));
        result.Insert(0, new LanguageItem("", "English"));
        return result;
    }
}

public sealed record LanguageItem(string Name, string Title)
{
    public override string ToString() => Title;
}

/// <summary>Использование в XAML: <c>{s:Loc Key=Controllers}</c>.</summary>
[MarkupExtensionReturnType(ReturnType = typeof(string))]
public sealed partial class LocExtension : MarkupExtension
{
    public string Key { get; set; }

    protected override object ProvideValue() => Loc.Get(Key);
}