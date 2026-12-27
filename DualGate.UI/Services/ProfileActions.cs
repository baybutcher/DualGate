using System.Xml;
using System.Xml.Linq;
using DS4Windows;
using DualGate.Views;
using DS4WinWPF;
using Microsoft.UI.Xaml;

namespace DualGate.Services;

/// <summary>Действия с профилями: их вызывают и вкладка «Профили», и карточка контроллера.</summary>
public static class ProfileActions
{
    private static FrameworkElement Owner => App.Current.Window.DialogOwner;
    private static ProfileList Profiles => Host.Current.Profiles;

    public static string FileOf(string name) => Path.Combine(Global.appdatapath, "Profiles", name + ".xml");

    public static async Task CreateAsync(int device = Global.TEST_PROFILE_INDEX)
    {
        var editor = App.Current.Window.ProfileEditor;
        if (editor.Parent is not null) return;
        editor.Open(device, null);
        if (!await editor.ChoosePresetAsync())
        {
            App.Current.Window?.ReleaseEditorSoon();
            return;
        }
        await App.Current.Window.ShowEditorAsync(editor);
    }

    public static async Task EditAsync(ProfileEntity profile, int device = Global.TEST_PROFILE_INDEX)
    {
        var editor = App.Current.Window.ProfileEditor;
        if (editor.Parent is not null) return; // уже открыт
        ProfileHaptics.Flush();
        editor.Open(device, profile);
        await App.Current.Window.ShowEditorAsync(editor);
    }

    public static async Task RenameAsync(ProfileEntity profile)
    {
        ProfileHaptics.Flush();
        string old = profile.Name;
        string name = await Dialogs.AskNameAsync(Owner, Loc.Get("RenameProfile"), old,
            text => text.Equals(old, StringComparison.OrdinalIgnoreCase) ? "" : CheckName(text));
        if (name is null || name == old) return;
        if (Try(() => profile.RenameProfile(name))) Host.Current.ProfileRenamed(old, name);
    }

    public static async Task DuplicateAsync(ProfileEntity profile)
    {
        string name = await Dialogs.AskNameAsync(Owner, Loc.Get("Duplicate"), $"{profile.Name} (2)", CheckName);
        ProfileHaptics.Flush();
        if (name is not null && Try(() => File.Copy(FileOf(profile.Name), FileOf(name)))) Profiles.AddProfileSort(name);
    }

    public static async Task DeleteAsync(ProfileEntity profile)
    {
        string text = Loc.Get("Resources:ProfileCannotRestore").Replace("*Profile name*", $"\"{profile.Name}\"");
        if (!await Dialogs.ConfirmAsync(Owner, text, Loc.Get("Resources:DeleteProfile"))) return;
        if (Try(profile.DeleteFile)) Profiles.ProfileListCol.Remove(profile);
    }

    /// <summary>Меняет в файле профиля только виртуальный геймпад. None — без него. Контроллеры с этим профилем сразу перечитывают его.</summary>
    public static void SetOutput(ProfileEntity profile, OutContType type)
    {
        ProfileHaptics.Flush(); // профиль сейчас перечитают из файла
        bool saved = ChangeFile(profile.Name, root =>
        {
            root.SetElementValue("DinputOnly", type == OutContType.None ? "True" : "False");
            if (type != OutContType.None) root.SetElementValue("OutputContDevice", type.ToString());
        });
        if (saved) profile.FireSaved();
    }

    /// <summary>Правит часть файла профиля, не трогая остальное.</summary>
    public static bool ChangeFile(string name, Action<XElement> change) => Try(() =>
    {
        var document = XDocument.Load(FileOf(name), LoadOptions.PreserveWhitespace);
        change(document.Root);
        using var writer = new StreamWriter(FileOf(name)); // UTF-8 без BOM, как пишет ядро
        document.Save(writer, SaveOptions.DisableFormatting);
    });

    public static async Task ImportAsync()
    {
        string source = await Dialogs.OpenFileAsync(Owner, ".xml");
        if (source is null) return;

        string name = Path.GetFileNameWithoutExtension(source);
        if (File.Exists(FileOf(name)))
            name = await Dialogs.AskNameAsync(Owner, Loc.Get("Import"), $"{name} (2)", CheckName);
        if (name is not null && Try(() => File.Copy(source, FileOf(name)))) Profiles.AddProfileSort(name);
    }

    public static async Task ExportAsync(ProfileEntity profile)
    {
        string target = await Dialogs.SaveFileAsync(Owner, profile.Name, "DualGate Profile", ".xml");
        ProfileHaptics.Flush();
        if (target is not null) Try(() => File.Copy(FileOf(profile.Name), target, overwrite: true));
    }

    /// <summary>Годится ли имя для нового файла профиля. Возвращает текст ошибки или null.</summary>
    public static string CheckName(string name)
    {
        if (name.Length == 0) return "";
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.EndsWith('.')) return Loc.Get("Ui.BadName");
        return File.Exists(FileOf(name)) ? Loc.Get("Ui.NameTaken") : null;
    }

    private static bool Try(Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException)
        {
            Log.Add(ex.Message, warning: true);
            Host.Current.Notice(ex.Message);
            return false;
        }
    }
}
