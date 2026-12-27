using DS4Windows;
using DualGate.Services;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace DualGate.Views;

/// <summary>Отдельное окно первого запуска: выбор папки настроек до открытия главного окна.</summary>
public sealed partial class SetupWindow : Window
{
    private readonly TaskCompletionSource closed = new();

    private SetupWindow(FrameworkElement content, int width, int height)
    {
        Title = "DualGate";
        SystemBackdrop = new MicaBackdrop();
        content.Margin = new Thickness(20);
        Content = new Grid
        {
            RequestedTheme = App.Current.Theme,
            FlowDirection = Loc.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
            Children = { new ScrollViewer { Content = content } },
        };
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "DualGate.ico"));
        Closed += (_, _) => closed.TrySetResult();

        ((FrameworkElement)Content).Loaded += (_, _) =>
        {
            WindowEdge.Fill(this, ((FrameworkElement)Content).ActualTheme == ElementTheme.Dark);
            double scale = Content.XamlRoot.RasterizationScale;
            var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
            int w = Math.Min((int)(width * scale), area.Width), h = Math.Min((int)(height * scale), area.Height);
            AppWindow.MoveAndResize(new RectInt32(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h));
        };
    }

    /// <summary>Папка для настроек. null — окно закрыли.</summary>
    public static async Task<string> ShowFirstRunAsync()
    {
        string result = null;
        SetupWindow window = null;

        var appData = Option("Appdata", Global.appDataPpath, isChecked: true);
        var program = Option("ProgramFolder", Global.exedirpath, isChecked: false);
        program.IsEnabled = !Global.AdminNeeded(); // в Program Files без прав администратора не записать

        var accept = new Button
        {
            Content = Loc.Get("Accept"),
            Style = (Style)Application.Current.Resources["AccentButtonStyle"],
            MinWidth = 120,
            Margin = new Thickness(0, 16, 0, 0),
        };
        accept.Click += (_, _) =>
        {
            result = program.IsChecked == true ? Global.exedirpath : Global.appDataPpath;
            window.Close();
        };

        var panel = new StackPanel
        {
            Spacing = 4,
            Children =
            {
                Heading("Ui.WhereToSave"),
                appData,
                program,
                accept,
            },
        };
        if (Global.multisavespots)
            panel.Children.Insert(1, new InfoBar { IsOpen = true, IsClosable = false, Message = Loc.Get("Ui.TwoConfigs"), Severity = InfoBarSeverity.Warning });

        window = new SetupWindow(panel, 560, 380);
        window.Activate();
        await window.closed.Task;
        return result;
    }

    private static TextBlock Heading(string key) => new()
    {
        Text = Loc.Get(key),
        TextWrapping = TextWrapping.Wrap,
        Style = (Style)Application.Current.Resources["SubtitleTextBlockStyle"],
        Margin = new Thickness(0, 12, 0, 4),
    };

    private static RadioButton Option(string key, string path, bool isChecked) => new()
    {
        GroupName = "folder",
        IsChecked = isChecked,
        Content = new StackPanel
        {
            Children =
            {
                new TextBlock { Text = Loc.Get(key) },
                new TextBlock { Text = path, Style = (Style)Application.Current.Resources["SecondaryTextStyle"], TextWrapping = TextWrapping.Wrap },
            },
        },
    };
}
