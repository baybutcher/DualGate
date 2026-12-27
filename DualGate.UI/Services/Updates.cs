using DS4Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DualGate.Services;

/// <summary>
/// Проверка новых версий. Сама программа ничего не скачивает: открывается страница выпусков.
/// </summary>
public static class Updates
{
    private const string ReleasesPage = "https://github.com/baybutcher/DualGate/releases";

    public static async Task CheckOnStartAsync()
    {
        if (Global.CheckWhen <= 0 || DateTime.UtcNow < Global.LastChecked + TimeSpan.FromHours(Global.CheckWhen)) return;
        Global.LastChecked = DateTime.UtcNow;
        if ((await FindNewerAsync()).Version is not { } version) return;

        Log.Add(Loc.Format("Ui.UpdateFound", version));
        if (App.Current.Window is { } window) await OfferAsync(window.DialogOwner, version);
    }

    public static async Task CheckNowAsync(FrameworkElement owner)
    {
        var (version, error) = await FindNewerAsync();
        if (version is not null) await OfferAsync(owner, version);
        else if (error is not null) await Dialogs.MessageAsync(owner, error);
        else await Dialogs.MessageAsync(owner, DS4WinWPF.Properties.Resources.UpToDate);
    }

    public static async Task ShowChangelogAsync(FrameworkElement owner)
    {
        string text;
        try
        {
            text = await Task.Run(() => Changelog.GetChangelogMarkdown(true));
        }
        catch (Exception ex)
        {
            text = ex.GetBaseException().Message; // нет сети
        }
        await Dialogs.MessageAsync(owner, string.IsNullOrWhiteSpace(text) ? ReleasesPage : PlainText(text), Loc.Get("Changelog"));
    }

    private static Task<(Version Version, string Error)> FindNewerAsync() => Task.Run(() =>
    {
        try
        {
            return (Changelog.CheckNewerVersionExists(out Version version, false) ? version : null, (string)null);
        }
        catch (Exception ex)
        {
            string error = ex.GetBaseException().Message; // нет сети
            Log.Add(error, warning: true);
            return (null, error);
        }
    });

    private static async Task OfferAsync(FrameworkElement owner, Version version)
    {
        string changes = await Task.Run(() => Changelog.GetChangelogMarkdown(false));
        var dialog = new ContentDialog
        {
            Title = Loc.Format("Ui.UpdateFound", version),
            Content = new ScrollViewer
            {
                Content = new TextBlock { Text = PlainText(changes ?? ""), TextWrapping = TextWrapping.Wrap },
            },
            PrimaryButtonText = Loc.Get("Ui.OpenReleases"),
            CloseButtonText = Loc.Get("Ui.Later"),
            DefaultButton = ContentDialogButton.Primary,
        };
        if (await Dialogs.ShowAsync(owner, dialog) == ContentDialogResult.Primary) Shell.Open(ReleasesPage);
    }

    // Полноценный Markdown ради списка изменений не нужен: убираем разметку, оставляем текст.
    private static string PlainText(string markdown) =>
        string.Join('\n', markdown.ReplaceLineEndings("\n").Split('\n').Select(l => l.TrimStart('#', ' ').Replace("**", "").Replace("`", "")));
}
