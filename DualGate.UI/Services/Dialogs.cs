using System.Runtime.InteropServices;
using DualGate.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.Storage.Pickers;

namespace DualGate.Services;

/// <summary>
/// Диалоги поверх окна, в котором находится переданный элемент.
/// WinUI разрешает только один ContentDialog на окно, поэтому второй ждёт закрытия первого.
/// </summary>
public static class Dialogs
{
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public static async Task<ContentDialogResult> ShowAsync(FrameworkElement owner, ContentDialog dialog)
    {
        await Gate.WaitAsync();
        try
        {
            if (owner?.XamlRoot is null) return ContentDialogResult.None; // окно уже закрыли
            dialog.XamlRoot = owner.XamlRoot;
            dialog.RequestedTheme = App.Current.Theme;
            dialog.FlowDirection = Loc.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            return await dialog.ShowAsync();
        }
        catch (COMException)
        {
            return ContentDialogResult.None; // окно закрыли, пока диалог открывался
        }
        finally
        {
            Gate.Release();
        }
    }

    public static Task MessageAsync(FrameworkElement owner, string text, string title = "DualGate") =>
        ShowAsync(owner, new ContentDialog
        {
            Title = title,
            Content = Scrollable(text),
            CloseButtonText = Loc.Get("Ui.Ok"),
        });

    public static async Task<bool> ConfirmAsync(FrameworkElement owner, string text, string title, string yes = null, string no = null) =>
        await ShowAsync(owner, new ContentDialog
        {
            Title = title,
            Content = Scrollable(text),
            PrimaryButtonText = yes ?? Loc.Get("Ui.Yes"),
            CloseButtonText = no ?? Loc.Get("Ui.No"),
            DefaultButton = ContentDialogButton.Close,
        }) == ContentDialogResult.Primary;

    /// <summary>
    /// Просит ввести имя. <paramref name="validate"/> возвращает текст ошибки или null.
    /// Результат null — пользователь отменил.
    /// </summary>
    public static async Task<string> AskNameAsync(FrameworkElement owner, string title, string initial, Func<string, string> validate)
    {
        var box = new TextBox { Text = initial, MinWidth = 320 };
        var error = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Foreground = ThemeBrush.Get("SystemFillColorCriticalBrush"),
        };
        var dialog = new ContentDialog
        {
            Title = title,
            Content = new StackPanel { Spacing = 8, Children = { box, error } },
            PrimaryButtonText = Loc.Get("Save"),
            CloseButtonText = Loc.Get("Cancel"),
            DefaultButton = ContentDialogButton.Primary,
        };

        void Check()
        {
            string problem = validate(box.Text.Trim());
            error.Text = problem ?? "";
            dialog.IsPrimaryButtonEnabled = problem is null;
        }
        box.TextChanged += (_, _) => Check();
        box.Loaded += (_, _) => box.SelectAll();
        Check();
        return await ShowAsync(owner, dialog) == ContentDialogResult.Primary ? box.Text.Trim() : null;
    }

    private static ScrollViewer Scrollable(string text) => new()
    {
        Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true },
    };

    // ---- Файлы ----

    public static async Task<string> OpenFileAsync(FrameworkElement owner, params string[] extensions)
    {
        var picker = new FileOpenPicker(owner.XamlRoot.ContentIslandEnvironment.AppWindowId);
        foreach (string extension in extensions) picker.FileTypeFilter.Add(extension);
        return (await picker.PickSingleFileAsync())?.Path;
    }

    public static async Task<string> SaveFileAsync(FrameworkElement owner, string name, string typeName, string extension)
    {
        var picker = new FileSavePicker(owner.XamlRoot.ContentIslandEnvironment.AppWindowId)
        {
            SuggestedFileName = name,
            DefaultFileExtension = extension,
        };
        picker.FileTypeChoices.Add(typeName, [extension]);
        return (await picker.PickSaveFileAsync())?.Path;
    }

    public static async Task<string> OpenFolderAsync(FrameworkElement owner)
    {
        var picker = new FolderPicker(owner.XamlRoot.ContentIslandEnvironment.AppWindowId);
        return (await picker.PickSingleFolderAsync())?.Path;
    }
}
