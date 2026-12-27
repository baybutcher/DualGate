using System.Runtime.InteropServices;

namespace DualGate.Services;

/// <summary>
/// Значок в трее на чистом Win32. Меню показывает <see cref="TrayMenu"/>.
/// Протокол уведомлений версии 4: один клик = одно событие, работает и клавиатура (Win+B, Enter, Shift+F10).
/// </summary>
public sealed partial class TrayIcon : IDisposable
{
    private const uint WM_APP_TRAY = 0x8001;
    private const uint WM_CONTEXTMENU = 0x007B, WM_SETTINGCHANGE = 0x001A;
    private const uint WM_MBUTTONUP = 0x0208;
    private const uint NIN_SELECT = 0x0400;
    private const uint NIN_KEYSELECT = 0x0401;

    private const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIM_SETVERSION = 4;
    private const uint NIF_MESSAGE = 0x01, NIF_ICON = 0x02, NIF_TIP = 0x04, NIF_INFO = 0x10, NIF_SHOWTIP = 0x80;
    private const uint NOTIFYICON_VERSION_4 = 4;
    private const uint NIIF_INFO = 1, NIIF_WARNING = 2;

    private const uint IMAGE_ICON = 1, LR_LOADFROMFILE = 0x10;
    private const int SM_CXSMICON = 49;
    private const uint MSGFLT_ALLOW = 1;

    private readonly Action onOpen;
    private readonly Action<int, int> onMenu;
    private readonly Action onMiddleClick;
    private readonly WndProc wndProc; // держим ссылку, иначе делегат соберёт GC
    private readonly uint taskbarCreated;
    private readonly IntPtr hwnd;

    private readonly UiTimer addAgain;
    private IntPtr icon;
    private string tooltip;
    private bool disposed;

    /// <summary>
    /// Остальные сообщения скрытого окна: подключение устройств, команды от других копий, завершение сеанса.
    /// Окно живёт всё время работы программы, в отличие от главного. Вернуть null — обработать как обычно.
    /// </summary>
    public Func<uint, IntPtr, IntPtr, IntPtr?> MessageHook { get; set; }

    public IntPtr Handle => hwnd;
    public const string WindowClass = "DualGateTray";

    public TrayIcon(string iconFile, string tooltip, Action onOpen, Action<int, int> onMenu, Action onMiddleClick)
    {
        this.onMiddleClick = onMiddleClick;
        this.onOpen = onOpen;
        this.onMenu = onMenu;
        this.tooltip = tooltip;
        wndProc = HandleMessage;
        addAgain = new UiTimer(TimeSpan.FromSeconds(2), AddToTaskbar);

        string className = WindowClass;
        IntPtr instance = GetModuleHandleW(null);
        var wc = new WNDCLASSW
        {
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(wndProc),
            hInstance = instance,
            lpszClassName = className,
        };
        RegisterClassW(ref wc);

        // Обычное скрытое окно, а не message-only: иначе не придёт рассылка TaskbarCreated.
        hwnd = CreateWindowExW(0, className, IpcCommands.WindowTitle, 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);

        // Explorer после перезапуска просит заново добавить значки. Фильтр нужен при запуске от администратора.
        taskbarCreated = RegisterWindowMessageW("TaskbarCreated");
        ChangeWindowMessageFilterEx(hwnd, taskbarCreated, MSGFLT_ALLOW, IntPtr.Zero);

        icon = LoadIconFile(iconFile);
        AddToTaskbar();
    }

    /// <summary>Сменились настройки Windows, среди них может быть светлая или тёмная панель задач.</summary>
    public event Action TaskbarThemeChanged;

    public void SetIcon(string iconFile) => SetIcon(LoadIconFile(iconFile));

    /// <summary>Заряд геймпада вместо логотипа.</summary>
    public void SetBattery(int percent, bool charging)
    {
        using var theme = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        bool light = theme?.GetValue("SystemUsesLightTheme") is 1;
        SetIcon(BatteryIcon.Create(IconSize(), percent, charging, light));
    }

    private void SetIcon(IntPtr newIcon)
    {
        IntPtr old = icon;
        icon = newIcon;
        Notify(NIM_MODIFY, NIF_ICON);
        if (old != IntPtr.Zero) DestroyIcon(old);
    }

    public void SetTooltip(string text)
    {
        tooltip = text;
        Notify(NIM_MODIFY, NIF_TIP | NIF_SHOWTIP);
    }

    /// <summary>Всплывающее уведомление Windows от имени значка.</summary>
    public void ShowNotification(string text, bool warning)
    {
        var data = CreateData(NIF_INFO);
        data.szInfoTitle = "DualGate";
        data.szInfo = text.Length > 255 ? text[..255] : text;
        data.dwInfoFlags = warning ? NIIF_WARNING : NIIF_INFO;
        if (!disposed) Shell_NotifyIconW(NIM_MODIFY, ref data);
    }

    // При входе в Windows панель задач бывает ещё занята и значок не принимает. Без окна программа стала бы невидимой.
    private void AddToTaskbar()
    {
        addAgain.Stop();
        if (Notify(NIM_ADD, NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP)) Notify(NIM_SETVERSION, 0);
        else if (!disposed && !Notify(NIM_MODIFY, NIF_TIP | NIF_SHOWTIP)) addAgain.Start();
    }

    private bool Notify(uint message, uint flags)
    {
        if (disposed) return false;
        var data = CreateData(flags);
        return Shell_NotifyIconW(message, ref data);
    }

    private NOTIFYICONDATAW CreateData(uint flags) => new()
    {
        cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
        hWnd = hwnd,
        uID = 1,
        uFlags = flags,
        uCallbackMessage = WM_APP_TRAY,
        hIcon = icon,
        szTip = tooltip.Length > 127 ? tooltip[..127] : tooltip,
        uVersion = NOTIFYICON_VERSION_4,
    };

    private IntPtr HandleMessage(IntPtr window, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WM_APP_TRAY)
        {
            switch ((uint)(lParam.ToInt64() & 0xFFFF))
            {
                case NIN_SELECT:
                case NIN_KEYSELECT:
                    onOpen();
                    break;
                case WM_MBUTTONUP:
                    onMiddleClick();
                    break;
                case WM_CONTEXTMENU:
                    // Координаты со знаком: монитор слева или сверху от основного даёт отрицательные.
                    long pos = wParam.ToInt64();
                    onMenu((short)(pos & 0xFFFF), (short)((pos >> 16) & 0xFFFF));
                    break;
            }
            return IntPtr.Zero;
        }

        if (msg == taskbarCreated && taskbarCreated != 0)
            AddToTaskbar();
        if (msg == WM_SETTINGCHANGE && Marshal.PtrToStringUni(lParam) == "ImmersiveColorSet")
            TaskbarThemeChanged?.Invoke();

        return MessageHook?.Invoke(msg, wParam, lParam) ?? DefWindowProcW(window, msg, wParam, lParam);
    }

    private static int IconSize() => GetSystemMetricsForDpi(SM_CXSMICON, GetDpiForSystem());

    private static IntPtr LoadIconFile(string path)
    {
        int size = IconSize();
        return LoadImageW(IntPtr.Zero, path, IMAGE_ICON, size, size, LR_LOADFROMFILE);
    }

    public void Dispose()
    {
        if (disposed) return;
        addAgain.Stop();
        Notify(NIM_DELETE, 0);
        disposed = true;
        DestroyWindow(hwnd);
        if (icon != IntPtr.Zero) DestroyIcon(icon);
        icon = IntPtr.Zero;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSW
    {
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra, cbWndExtra;
        public IntPtr hInstance, hIcon, hCursor, hbrBackground;
        public string lpszMenuName, lpszClassName;
    }

    // Структура целиком: с урезанной cbSize Windows откатывается к старому протоколу.
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID, uFlags, uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState, dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassW(ref WNDCLASSW wc);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowExW(uint exStyle, string className, string name, uint style,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessageW(string name);

    [DllImport("user32.dll")]
    private static extern bool ChangeWindowMessageFilterEx(IntPtr hWnd, uint msg, uint action, IntPtr status);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadImageW(IntPtr instance, string name, uint type, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    [DllImport("user32.dll")]
    private static extern int GetSystemMetricsForDpi(int index, uint dpi);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string name);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIconW(uint message, ref NOTIFYICONDATAW data);
}
