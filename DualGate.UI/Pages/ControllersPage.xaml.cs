using System.Collections.ObjectModel;
using DS4Windows;
using DualGate.Models;
using DualGate.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;

namespace DualGate.Pages;

public sealed partial class ControllersPage : Page
{
    public ObservableCollection<ControllerItem> Items => Host.Current.Controllers.Items;

    public ControllersPage()
    {
        InitializeComponent();
        NavigationCacheMode = NavigationCacheMode.Enabled; // строим один раз, пока открыто окно
        var latency = new UiTimer(TimeSpan.FromSeconds(1), () =>
        {
            foreach (var item in Items) item.RefreshLatency();
        });
        Loaded += (_, _) =>
        {
            Host.Current.ControllersChanged += UpdateState;
            Host.Current.StateChanged += UpdateState;
            UpdateState();
            latency.Start();
        };
        Unloaded += (_, _) =>
        {
            Host.Current.ControllersChanged -= UpdateState;
            Host.Current.StateChanged -= UpdateState;
            latency.Stop();
            CompositionTarget.Rendering -= OnFrame;
        };
    }

    // Части карточек появляются по одной на кадр.
    private void BuildCards()
    {
        CompositionTarget.Rendering -= OnFrame;
        CompositionTarget.Rendering += OnFrame;
    }

    private void OnFrame(object sender, object e)
    {
        foreach (var item in Items)
            if (item.BuildNext()) return;
        CompositionTarget.Rendering -= OnFrame;
    }

    private void UpdateState()
    {
        bool empty = Items.Count == 0, running = Host.Hub.running;
        EmptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Text = running ? Loc.Format("NoControllersConnected", ControlService.CURRENT_DS4_CONTROLLER_LIMIT) : Loc.Get("Ui.ServiceStopped");
        EmptyHint.Text = Loc.Get(running ? "Ui.ConnectHint" : "Ui.StartHint");
        BuildCards();
    }

    private static ControllerItem ItemOf(object sender) => (ControllerItem)((FrameworkElement)sender).DataContext;

    private void OnDisconnectClick(object sender, RoutedEventArgs e) => ItemOf(sender).Disconnect();

    private void OnEditClick(object sender, RoutedEventArgs e)
    {
        var item = ItemOf(sender);
        if (item.ProfileIndex >= 0) _ = ProfileActions.EditAsync(Host.Current.Profiles.ProfileListCol[item.ProfileIndex], item.Index);
    }

    private void OnNewProfileClick(object sender, RoutedEventArgs e) => _ = ProfileActions.CreateAsync(ItemOf(sender).Index);
}
