using DualGate.Services;
using DS4WinWPF;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace DualGate.Pages;

public sealed partial class ProfilesPage : Page
{
    public ProfilesPage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            Host.Current.Controllers.ProfilesChanged += Refresh;
            Refresh();
        };
        Unloaded += (_, _) => Host.Current.Controllers.ProfilesChanged -= Refresh;
    }

    private ProfileEntity Selected =>
        Host.Current.Profiles.ProfileListCol.FirstOrDefault(p => p.Name == List.SelectedItem as string);

    public bool HasSelection(object item) => item is not null;

    // «Default» нужен программе под этим именем.
    public bool CanRename(object item) => item is string name && name != "Default";

    private void Refresh()
    {
        var names = Host.Current.Controllers.ProfileNames;
        object selected = List.SelectedItem;
        List.ItemsSource = names;
        List.SelectedItem = selected;
        EmptyText.Visibility = names.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnNew(object sender, RoutedEventArgs e) => _ = ProfileActions.CreateAsync();
    private void OnImport(object sender, RoutedEventArgs e) => _ = ProfileActions.ImportAsync();
    private void OnEdit(object sender, RoutedEventArgs e) => WithSelected(p => ProfileActions.EditAsync(p));
    private void OnRename(object sender, RoutedEventArgs e) => WithSelected(ProfileActions.RenameAsync);
    private void OnDuplicate(object sender, RoutedEventArgs e) => WithSelected(ProfileActions.DuplicateAsync);
    private void OnDelete(object sender, RoutedEventArgs e) => WithSelected(ProfileActions.DeleteAsync);
    private void OnExport(object sender, RoutedEventArgs e) => WithSelected(ProfileActions.ExportAsync);
    private void OnDoubleTapped(object sender, DoubleTappedRoutedEventArgs e) => WithSelected(p => ProfileActions.EditAsync(p));

    private void WithSelected(Func<ProfileEntity, Task> action)
    {
        if (Selected is { } profile) _ = action(profile);
    }
}
