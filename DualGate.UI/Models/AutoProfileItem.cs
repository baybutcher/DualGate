using System.Reflection;
using DualGate.Services;
using DS4WinWPF;
using DS4WinWPF.DS4Forms.ViewModels;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace DualGate.Models;

/// <summary>Программа в списке автопрофилей: сохранённая или найденная поиском.</summary>
public sealed partial class AutoProfileItem(ProgramItem program, string name = null) : ObservableModel
{
    // Восемь свойств SelectedIndexCon1…8 ядра удобнее перебирать.
    private static readonly PropertyInfo[] IndexProperties =
        Enumerable.Range(1, 8).Select(i => typeof(ProgramItem).GetProperty($"SelectedIndexCon{i}")).ToArray();

    private ImageSource icon;

    public ProgramItem Program { get; } = program;
    public string Path => Program.Path;
    public string Name => name ?? UiState.Current.ProgramNames.GetValueOrDefault(Path)
        ?? (string.IsNullOrEmpty(Program.Filename) ? Program.Title : Program.Filename);
    public bool IsSaved => Program.Exists;
    public ImageSource Icon => icon ??= Convert(Program.IconPng);

    public void Refresh() => RaiseAll();

    /// <summary>Имя профиля для контроллера, null — не менять.</summary>
    public string ProfileOf(int controller) =>
        Program.MatchedAutoProfile?.ProfileNames[controller] is { Length: > 0 } name && name != AutoProfileEntity.NONE_STRING ? name : null;

    /// <summary>0 — не менять профиль, дальше номера из списка профилей.</summary>
    public void SetProfileIndex(int controller, int index) => IndexProperties[controller].SetValue(Program, index);

    private static BitmapImage Convert(byte[] png)
    {
        if (png is null) return null;
        var image = new BitmapImage();
        image.SetSource(new MemoryStream(png).AsRandomAccessStream());
        return image;
    }
}

/// <summary>Строка «Контроллер N → профиль» в редакторе автопрофиля.</summary>
public sealed class AutoProfileSlot
{
    public string Label { get; set; }
    public List<string> Choices { get; set; }
    public int Index { get; set; }
}
