using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.Foundation;
using WinRT.Interop;

namespace DualGate.Services;

/// <summary>
/// Меню трея в стиле Windows 11. MenuFlyout нужен владелец, поэтому под курсором
/// ставится полностью прозрачное окно-якорь 1×1.
/// </summary>
public sealed partial class TrayMenu
{
    private static readonly Thickness ItemPadding = new(11, 4, 11, 5);
    private const double ItemHeight = 34; // вместе с полями по 2 сверху и снизу

    private readonly Window anchor;
    private readonly Grid host;
    private readonly IntPtr hwnd;
    private readonly Action onClosed;
    private MenuFlyout flyout;

    public TrayMenu(Action onClosed)
    {
        this.onClosed = onClosed;
        host = new Grid();
        anchor = new Window { Content = host, Title = "DualGate" };
        anchor.AppWindow.IsShownInSwitchers = false;

        if (anchor.AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsAlwaysOnTop = true;
        }

        hwnd = WindowNative.GetWindowHandle(anchor);
        SetWindowLongW(hwnd, GWL_EXSTYLE,
            GetWindowLongW(hwnd, GWL_EXSTYLE) | WS_EX_TOOLWINDOW | WS_EX_LAYERED | WS_EX_TRANSPARENT);
        SetLayeredWindowAttributes(hwnd, 0, 0, LWA_ALPHA);
    }

    public void Show(int x, int y, ElementTheme theme, IEnumerable<MenuFlyoutItemBase> items)
    {
        flyout?.Hide();
        host.RequestedTheme = theme;
        host.FlowDirection = Loc.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

        var menu = new MenuFlyout();
        foreach (var item in items)
        {
            SetHeight(item);
            menu.Items.Add(item);
        }
        menu.Closed += (_, _) =>
        {
            // Пока старое меню закрывалось, могло открыться новое — его якорь не трогаем.
            if (flyout != menu) return;
            flyout = null;
            anchor.AppWindow.Hide();
            onClosed();
        };
        flyout = menu;

        SetWindowPos(hwnd, HWND_TOPMOST, x, y, 1, 1, SWP_SHOWWINDOW);
        anchor.Activate();
        SetForegroundWindow(hwnd); // без этого меню не закроется по клику мимо

        if (host.IsLoaded) Open(menu);
        else host.Loaded += OnLoaded;

        void OnLoaded(object sender, RoutedEventArgs e)
        {
            host.Loaded -= OnLoaded;
            if (flyout == menu) Open(menu);
        }
    }

    /// <summary>
    /// Высота пунктов, включая вложенные меню. Именно Height, а не MinHeight: для касаний WinUI
    /// подставляет большие отступы, и меню вырастает.
    /// </summary>
    private static void SetHeight(MenuFlyoutItemBase item)
    {
        if (item is MenuFlyoutSeparator) return;
        item.Padding = ItemPadding;
        item.Height = ItemHeight;
        if (item is not MenuFlyoutSubItem parent) return;
        foreach (var child in parent.Items) SetHeight(child);
    }

    private void Open(MenuFlyout menu) => menu.ShowAt(host, new FlyoutShowOptions
    {
        Position = new Point(0, 0),
        Placement = FlyoutPlacementMode.TopEdgeAlignedLeft,
    });

    public void Close()
    {
        // Сначала забываем меню: его Closed придёт, когда окна-якоря уже не будет.
        var menu = flyout;
        flyout = null;
        menu?.Hide();
        anchor.Close();
    }

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000;
    private const uint LWA_ALPHA = 0x02, SWP_SHOWWINDOW = 0x40;
    private static readonly IntPtr HWND_TOPMOST = new(-1);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern bool SetLayeredWindowAttributes(IntPtr hWnd, uint key, byte alpha, uint flags);

    [DllImport("user32.dll")]
    private static extern int GetWindowLongW(IntPtr hWnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLongW(IntPtr hWnd, int index, int value);
}
