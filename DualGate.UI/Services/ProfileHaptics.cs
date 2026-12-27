using System.Xml.Linq;
using System.Xml.Serialization;
using DS4Windows;

namespace DualGate.Services;

/// <summary>Записывает в файл профиля только Audio Haptics, изменённые в карточке контроллера.</summary>
public static class ProfileHaptics
{
    private const string Element = "DetailedHaptics";
    private static readonly XmlSerializer serializer = new(typeof(HapticsSettings), new XmlRootAttribute(Element));
    private static readonly Dictionary<string, HapticsSettings> pending = [];
    private static readonly UiTimer timer = new(TimeSpan.FromMilliseconds(500), Flush);

    /// <summary>Профиль, который сейчас действует: автопрофиль и особое действие включают временный.</summary>
    private static string ProfileOf(int slot) => Global.useTempProfile[slot] ? Global.tempprofilename[slot] : Global.ProfilePath[slot];

    /// <summary>Запись откладывается, чтобы ползунок не писал файл на каждый шаг.</summary>
    public static void SaveSoon(int slot)
    {
        string name = ProfileOf(slot);
        if (string.IsNullOrEmpty(name)) return;
        var copy = new HapticsSettings();
        copy.CopyFrom(Global.HapticsSettings[slot]);
        pending[name] = copy;
        timer.Stop();
        timer.Start();
    }

    /// <summary>Записывает отложенное. Вызывать перед тем, как файл профиля прочитают или переименуют.</summary>
    public static void Flush()
    {
        timer.Stop();
        if (pending.Count == 0) return;
        var changes = pending.ToList();
        pending.Clear();
        foreach (var (name, settings) in changes) Save(name, settings);
    }

    private static void Save(string name, HapticsSettings settings)
    {
        bool cardChanged = false;
        bool saved = ProfileActions.ChangeFile(name, root =>
        {
            var old = root.Element(Element);
            cardChanged = ((bool?)old?.Element(nameof(settings.GameHaptics)) ?? true) != settings.GameHaptics;
            var element = ToXml(settings);
            if (old is not null) old.ReplaceWith(element);
            else root.Add("  ", element, "\n");
        });
        if (!saved) return;

        // Тот же профиль может быть и у других контроллеров.
        for (int slot = 0; slot < ControlService.CURRENT_DS4_CONTROLLER_LIMIT; slot++)
            if (Host.Hub.DS4Controllers[slot] is not null && ProfileOf(slot) == name) Global.HapticsSettings[slot].CopyFrom(settings);
        Host.Current.Controllers.RefreshHaptics();

        // Звуковую карту виртуальному DualSense добавляет и убирает только перезагрузка профиля.
        if (cardChanged) Host.Current.Profiles.ProfileListCol.FirstOrDefault(p => p.Name == name)?.FireSaved();
    }

    private static XElement ToXml(HapticsSettings settings)
    {
        var document = new XDocument();
        using (var writer = document.CreateWriter()) serializer.Serialize(writer, settings, new XmlSerializerNamespaces([System.Xml.XmlQualifiedName.Empty]));
        return XElement.Parse(document.Root.ToString().ReplaceLineEndings("\n  "), LoadOptions.PreserveWhitespace); // отступы как у соседей
    }
}
