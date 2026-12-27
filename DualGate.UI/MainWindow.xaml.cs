using System.Collections.Specialized;
using System.Runtime.InteropServices;
using DS4Windows;
using DualGate.Controls;
using DualGate.Pages;
using DualGate.Services;
using DualGate.Views;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.UI;
using WinRT.Interop;

namespace DualGate;

public sealed partial class MainWindow : Window
{
    // Под этот размер подогнаны все страницы; в нём же окно открывается впервые
    private const int MinWidth = 980, MinHeight = 640;

    private const string DriversTag = "Ui.Drivers";

    private static readonly Dictionary<string, Type> Pages = new()
    {
        ["Controllers"] = typeof(ControllersPage),
        ["Profiles"] = typeof(ProfilesPage),
        ["AutoProfiles"] = typeof(AutoProfilesPage),
        ["OutputSlots"] = typeof(OutputSlotsPage),
        ["Ui.GamepadTest"] = typeof(TestPage),
        ["Ui.SystemView"] = typeof(SystemPage),
        ["Log"] = typeof(LogPage),
        [DriversTag] = typeof(DriversPage),
        ["Settings"] = typeof(SettingsPage),
        ["Ui.About"] = typeof(AboutPage),
    };

    // Окно уничтожается при сворачивании в трей, поэтому открытая вкладка помнится здесь.
    private static string lastPage = "Controllers";

    private readonly UiTimer noticeTimer;
    private readonly Stack<EditorView> editors = new();

    private IEnumerable<NavigationViewItem> NavItems =>
        Nav.MenuItems.Concat(Nav.FooterMenuItems).Cast<NavigationViewItem>();

    public static void OpenDriversFirst() => lastPage = DriversTag;

    public bool IsActive { get; private set; }

    public MainWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "DualGate.ico"));

        RestoreBounds();
        // Нажатия геймпада (настоящего и нашего виртуального) не должны щёлкать по интерфейсу.
        Root.PreviewKeyDown += (_, e) => e.Handled |= KeyInput.IsGamepad(e.Key);
        Root.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnPressed), true);
        Root.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(OnReleased), true);
        Root.GettingFocus += OnGettingFocus;
        Root.ActualThemeChanged += (_, _) =>
        {
            ColorCaptionButtons();
            profileEditor = null; // часть кистей взята из прежней темы
        };
#if DEBUG
        MemoryLog.Track(this);
        Root.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) => MemoryLog.Pressed(e.OriginalSource)), true);
        PageFrame.Navigated += (_, e) => MemoryLog.Track(e.Content);
        SizeChanged += (_, e) => MemoryLog.Event($"окно {e.Size.Width:0}x{e.Size.Height:0}");
#endif
        ApplyTheme();
        ApplyLanguage();

        Nav.IsPaneOpen = UiState.Current.PaneOpen;
        LockPages();
        if (!NavItems.First(i => (string)i.Tag == lastPage).IsEnabled) lastPage = DriversTag;
        Nav.SelectedItem = NavItems.First(i => (string)i.Tag == lastPage);

        noticeTimer = new UiTimer(TimeSpan.FromSeconds(6), () => Notice.IsOpen = false);
        editorTimer = new UiTimer(TimeSpan.FromSeconds(30), ReleaseEditor);
        Notice.Closed += (_, _) => noticeTimer.Stop();
        Activated += (_, e) => IsActive = e.WindowActivationState != WindowActivationState.Deactivated;

        Listen();
    }

    private void Listen()
    {
        Log.Items.CollectionChanged += OnLogChanged;
        Host.Current.StateChanged += OnStateChanged;
        ShowLastMessage();
    }

    /// <summary>
    /// Прячет окно в трей и отпускает страницы с редактором. Само окно остаётся и потом показывается снова:
    /// каждое закрытое окно WinUI навсегда теряет ~2 МБ, 30 дескрипторов и 25 объектов GDI.
    /// </summary>
    public void Park()
    {
        AppWindow.Hide();
        IsActive = false;
        noticeTimer.Stop();
        editorTimer.Stop();
        Notice.IsOpen = false;
        Log.Items.CollectionChanged -= OnLogChanged;
        Host.Current.StateChanged -= OnStateChanged;
        UiState.Current.Save();

        // Сохранённые страницы и сам Frame держат друг друга, поэтому сначала пустеет запас страниц.
        int cache = PageFrame.CacheSize;
        PageFrame.CacheSize = 0;
        PageFrame.Content = null;
        PageFrame.CacheSize = cache;
        profileEditor = null;
    }

    /// <summary>Перед выходом из программы. С открытым редактором внутри закрытие спрятанного окна роняло WinUI.</summary>
    public void CloseForGood()
    {
        Content = null;
        Close();
    }

    /// <summary>Готовит спрятанное окно к показу: язык, тема, драйверы и мониторы за это время могли смениться.</summary>
    public void Unpark()
    {
        ApplyTheme();
        ApplyLanguage();
        LockPages();
        Listen();
        PageFrame.Navigate(Pages[lastPage]);
        PageFrame.BackStack.Clear();

        if (AppWindow.Presenter is OverlappedPresenter presenter && presenter.State != OverlappedPresenterState.Restored) presenter.Restore();
        var place = new RectInt32(AppWindow.Position.X, AppWindow.Position.Y, AppWindow.Size.Width, AppWindow.Size.Height);
        if (DisplayArea.GetFromRect(place, DisplayAreaFallback.None) is null) RestoreBounds(); // монитор отключили
    }

    private bool pressedEmpty; // нажали на место, где нечему взять фокус

    // WinUI оставляет фокус в поле ввода, если щёлкнуть по пустому месту: значение тогда не принимается.
    private void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        var box = Focused as TextBox;
        pressedEmpty = true;
        for (var at = e.OriginalSource as DependencyObject; at is not null; at = VisualTreeHelper.GetParent(at))
        {
            if (at is NumberBox || (at is Control { IsTabStop: true } and not (ScrollViewer or UserControl) && at.GetType() != typeof(ContentControl)))
                pressedEmpty = false; // обёртки щелчком фокус не берут, а ScrollViewer есть и у самого окна
            if (at == box || at is NumberBox) return;
        }
        // Кнопки и списки забирают фокус сами, поэтому сначала даём им это сделать.
        if (box is not null) LeaveBox(box);
    }

    // При отпускании кнопки мыши ScrollViewer отдаёт фокус первому элементу внутри и прокручивается к нему.
    private void OnGettingFocus(UIElement sender, GettingFocusEventArgs e)
    {
        if (pressedEmpty && e.FocusState == FocusState.Pointer) e.TryCancel();
    }

    private void OnReleased(object sender, PointerRoutedEventArgs e)
    {
        if (pressedEmpty) LeaveBox(null);
        DispatcherQueue.TryEnqueue(() => pressedEmpty = false); // корневой ScrollViewer раздаёт фокус уже после этого события
    }

    /// <param name="box">Поле, из которого уходим; null — любое.</param>
    private void LeaveBox(TextBox box) => DispatcherQueue.TryEnqueue(() =>
    {
        if (Focused is not TextBox now || (box is not null && now != box)) return;
        FocusSink.IsTabStop = true;
        FocusSink.Focus(FocusState.Programmatic);
    });

    private object Focused => Root.XamlRoot is { } root ? FocusManager.GetFocusedElement(root) : null;

    private void OnSinkLostFocus(object sender, RoutedEventArgs e) => FocusSink.IsTabStop = false; // клавишей Tab сюда не попасть

    public void BringToFront()
    {
        AppWindow.Show();
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
            presenter.Restore();
        Activate();
        SetForegroundWindow(WindowNative.GetWindowHandle(this));
    }

    public void ApplyTheme()
    {
        Root.RequestedTheme = App.Current.Theme;
        ColorCaptionButtons();
    }

    // Системные кнопки окна сами за темой приложения не следуют: без этого они белые на белом.
    private void ColorCaptionButtons()
    {
        bool dark = Root.ActualTheme == ElementTheme.Dark;
        WindowEdge.Fill(this, dark);
        Color text = dark ? Colors.White : Colors.Black;
        byte tone = dark ? (byte)255 : (byte)0;

        var bar = AppWindow.TitleBar;
        bar.ButtonForegroundColor = bar.ButtonHoverForegroundColor = bar.ButtonPressedForegroundColor = text;
        bar.ButtonInactiveForegroundColor = Color.FromArgb(255, 128, 128, 128);
        bar.ButtonHoverBackgroundColor = Color.FromArgb(24, tone, tone, tone);
        bar.ButtonPressedBackgroundColor = Color.FromArgb(16, tone, tone, tone);
    }

    /// <summary>Перечитывает строки после смены языка и заново открывает текущую вкладку.</summary>
    public void Reload()
    {
        ApplyLanguage();
        profileEditor = null;
        int cache = PageFrame.CacheSize;
        PageFrame.CacheSize = 0; // сохранённые страницы — на прежнем языке
        PageFrame.CacheSize = cache;
        PageFrame.Navigate(Pages[lastPage]);
        PageFrame.BackStack.Clear();
    }

    // ---- Редакторы и диалоги ----

    /// <summary>Элемент, поверх которого показывать диалоги.</summary>
    public FrameworkElement DialogOwner => Root;

    public bool IsEditing => editors.Count > 0;

    private readonly UiTimer editorTimer; // после закрытия редактора профиля
    private ProfileEditor profileEditor;

    /// <summary>
    /// Редактор профиля один на окно: строить его заново на каждое открытие долго, и память от этого росла.
    /// Ненужный отпускается через 30 секунд.
    /// </summary>
    public ProfileEditor ProfileEditor
    {
        get
        {
            editorTimer.Stop();
            return profileEditor ??= new ProfileEditor();
        }
    }

    /// <summary>Редактор профиля закрыт или так и не показан.</summary>
    public void ReleaseEditorSoon()
    {
        editorTimer.Stop();
        editorTimer.Start();
    }

    private void ReleaseEditor()
    {
        editorTimer.Stop();
        profileEditor = null;
        MemoryTrimmer.CollectUnused();
    }

    /// <summary>Закрывает все редакторы без вопросов, правки теряются.</summary>
    public void CancelEditors()
    {
        foreach (var editor in editors.ToArray()) editor.Cancel();
    }

    /// <summary>Открывает редактор поверх вкладок и ждёт закрытия. true — пользователь сохранил.</summary>
    public async Task<bool> ShowEditorAsync(EditorView editor)
    {
        // Нижний редактор остаётся в дереве, но скрыт: так он не теряет состояние и не ловит ввод.
        if (editors.TryPeek(out var below)) below.Visibility = Visibility.Collapsed;
        editors.Push(editor);
#if DEBUG
        MemoryLog.Track(editor);
#endif
        Overlay.Children.Add(editor);
        editor.TitleChanged += ShowTitle;
        UpdateOverlay();
        Motion.Appear(editor, 48, 320);

        bool saved = await editor.Completion;

        editors.Pop();
        editor.TitleChanged -= ShowTitle;
#if DEBUG
        MemoryLog.Event("закрыт " + editor.GetType().Name);
#endif
        Overlay.Children.Remove(editor);
        if (editor == profileEditor) ReleaseEditorSoon();
        if (editors.TryPeek(out below)) below.Visibility = Visibility.Visible;
        UpdateOverlay();
        Motion.Appear(below ?? (UIElement)Nav, 0, 200);
        return saved;
    }

    public Task CloseEditorAsync() => editors.TryPeek(out var top) ? top.RequestCloseAsync() : Task.CompletedTask;

    private void UpdateOverlay()
    {
        Overlay.Visibility = IsEditing ? Visibility.Visible : Visibility.Collapsed;
        Nav.Visibility = IsEditing ? Visibility.Collapsed : Visibility.Visible;
        AppTitleBar.IsPaneToggleButtonVisible = !IsEditing;
        ShowTitle();
    }

    private void ShowTitle() => AppTitleBar.Title = editors.TryPeek(out var top) && top.WindowTitle is { } title ? title : "DualGate";

    public Task<bool> ConfirmExitAsync() => Dialogs.ConfirmAsync(Root, Loc.Get("Resources:CloseConfirm"), Loc.Get("Resources:Confirm"));

    /// <summary>Сообщение внизу окна, скрывается само.</summary>
    public void ShowNotice(string title, string message)
    {
        Notice.Title = title;
        Notice.Message = message;
        Notice.IsOpen = true;
        noticeTimer.Stop();
        noticeTimer.Start();
    }

    // ---- Размер ----

    public void RememberSize()
    {
        double scale = Scale;
        UiState.Current.WindowWidth = (int)Math.Round(AppWindow.Size.Width / scale);
        UiState.Current.WindowHeight = (int)Math.Round(AppWindow.Size.Height / scale);
    }

    private double Scale => GetDpiForWindow(WindowNative.GetWindowHandle(this)) / 96.0;

    private void RestoreBounds()
    {
        var state = UiState.Current;
        double scale = Scale;
        RectInt32 area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;

        int Fit(int saved, int min, int available) => Math.Min((int)(Math.Max(saved, min) * scale), available);

        int width = Fit(state.WindowWidth, MinWidth, area.Width);
        int height = Fit(state.WindowHeight, MinHeight, area.Height);
        AppWindow.MoveAndResize(new RectInt32(
            area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height));

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = (int)(MinWidth * scale);
            presenter.PreferredMinimumHeight = (int)(MinHeight * scale);
        }
    }

    // ---- Меню и строка состояния ----

    private void ApplyLanguage()
    {
        Root.FlowDirection = Loc.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        foreach (var item in NavItems) item.Content = Loc.Get((string)item.Tag);
        UpdateStartButton();
    }

    private void OnStateChanged()
    {
        UpdateStartButton();
        LockPages();
    }

    /// <summary>Верхние вкладки закрыты, пока нет ни usbip-win2, ни подходящего ViGEmBus.</summary>
    public void LockPages()
    {
        bool ready = Drivers.Ready;
        foreach (var item in Nav.MenuItems.Cast<NavigationViewItem>()) item.IsEnabled = ready;
    }

    private void UpdateStartButton()
    {
        bool running = Host.Hub.running;
        StartText.Text = Loc.Get(running ? "StopText" : "StartText");
        StartButton.IsEnabled = !Host.Current.Busy;
        AutomationProperties.SetName(StartButton, StartText.Text);
    }

    private void OnPaneToggle(TitleBar sender, object args)
    {
        Nav.IsPaneOpen = !Nav.IsPaneOpen;
        UiState.Current.PaneOpen = Nav.IsPaneOpen;
    }

    private void OnNavigate(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is not NavigationViewItem item) return;
        lastPage = (string)item.Tag;
        if (PageFrame.Content is null) OpenPage();
        else DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, OpenPage); // сначала меню отметит пункт
    }

    private void OpenPage()
    {
        if (PageFrame.CurrentSourcePageType == Pages[lastPage]) return;
        PageFrame.Navigate(Pages[lastPage]);
        PageFrame.BackStack.Clear();
    }

    private void OnStartClick(object sender, RoutedEventArgs e) => _ = Host.Current.ToggleServiceAsync();

    private void OnLogChanged(object sender, NotifyCollectionChangedEventArgs e) => ShowLastMessage();

    private void ShowLastMessage() => LastMessage.Text = Log.Items.LastOrDefault()?.Message ?? "";

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}
