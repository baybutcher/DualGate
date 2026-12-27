using System.Diagnostics;
using System.Runtime.InteropServices;
using DualGate.Services;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace DualGate.Controls;

/// <summary>
/// Список строк одной высоты, в котором всегда видно целое их число: высота строк подгоняется под место,
/// а прокрутка идёт по целым строкам.
/// </summary>
public sealed partial class SteppedList : Grid
{
    private const double MinStep = 54, Gap = 6, ScrollMs = 400;
    private const uint SpiGetWheelScrollLines = 0x68;
    private const int Notch = 120;

    private ScrollViewer scroll;
    private readonly UiTimer settled; // размер перестал меняться
    private double step;
    private int frozen = -1; // пока окно тянут: сколько строк выше видимых
    private double frozenStep; // и их прежняя высота
    private double wheel;
    private int target;
    private Stopwatch run; // идёт прокрутка колесом
    private double from;

    public SteppedList()
    {
        Children.Add(List);
        settled = new UiTimer(TimeSpan.FromMilliseconds(150), Fit);
        SizeChanged += (_, _) => OnResized();
        List.Loaded += (_, _) => Attach();
        List.Unloaded += (_, _) =>
        {
            StopScroll();
            settled.Stop();
        };
    }

    public ListView List { get; } = new() { VerticalAlignment = VerticalAlignment.Top, SelectionMode = ListViewSelectionMode.Single };

    private int Top => step > 0 && scroll is not null ? (int)Math.Round(scroll.VerticalOffset / step) : 0;

    /// <summary>
    /// Подгоняет высоту строк под место. Вызвать и после заполнения списка.
    /// Доли точки остаются пустым местом снизу: иначе строки размоются.
    /// </summary>
    public void Fit()
    {
        settled.Stop();
        if (ActualHeight < MinStep) return;
        int top = frozen >= 0 ? frozen : Top;
        double before = frozen >= 0 ? frozenStep : step;
        frozen = -1;
        step = FittedStep();
        SetHeights(0);
        if (before == step || top == 0) return;
        StopScroll();
        target = top;
        List.UpdateLayout();
        scroll?.ChangeView(null, top * step, null, true);
    }

    /// <summary>
    /// Пока окно тянут, строки выше видимых не меняются: тогда прокрутку не надо двигать вслед за их высотой,
    /// а она отстаёт на кадр, и список дрожал бы. Их высота догоняет в <see cref="Fit"/>.
    /// </summary>
    private void OnResized()
    {
        if (ActualHeight < MinStep) return;
        if (step == 0 || scroll is null)
        {
            Fit();
            return;
        }
        if (frozen < 0)
        {
            frozen = run is null ? Top : target;
            frozenStep = step;
            if (run is not null)
            {
                StopScroll();
                scroll.ChangeView(null, frozen * step, null, true);
            }
        }
        step = FittedStep();
        // У конца списка новые строки появляются сверху.
        frozen = Math.Clamp(List.Items.Count - Count(step), 0, frozen);
        SetHeights(frozen);
        settled.Stop();
        settled.Start();
    }

    private double FittedStep()
    {
        double scale = XamlRoot?.RasterizationScale ?? 1;
        return Math.Floor((ActualHeight + Gap) / Count(MinStep) * scale) / scale;
    }

    private void SetHeights(int first)
    {
        for (int i = first; i < List.Items.Count; i++)
        {
            if (List.Items[i] is not ListViewItem item) continue;
            item.Height = step - Gap;
            item.Margin = new Thickness(0, 0, 0, i == List.Items.Count - 1 ? 0 : Gap);
        }
        // Кончается ровно на нижней строке, без промежутка: уходящие вниз строки исчезают сразу за ней.
        List.Height = Count(step) * step - Gap;
    }

    private int Count(double height) => Math.Max(1, (int)((ActualHeight + Gap) / height));

    private void Attach()
    {
        Fit();
        if (scroll is not null || List.ItemsPanelRoot is not { } panel) return;
        for (DependencyObject parent = panel; parent is not null && scroll is null; parent = VisualTreeHelper.GetParent(parent)) scroll = parent as ScrollViewer;
        if (scroll is null) return;
        panel.Background = new SolidColorBrush(Colors.Transparent); // чтобы колесо ловилось и в промежутках
        panel.PointerWheelChanged += OnWheel;
        // Полосу прокрутки могли отпустить посреди строки.
        scroll.ViewChanged += (_, e) =>
        {
            if (e.IsIntermediate || run is not null || frozen >= 0) return;
            target = Top;
            if (Math.Abs(scroll.VerticalOffset - target * step) > 0.5) scroll.ChangeView(null, target * step, null);
        };
    }

    private void OnWheel(object sender, PointerRoutedEventArgs e)
    {
        var properties = e.GetCurrentPoint(null).Properties;
        if (properties.IsHorizontalMouseWheel || e.KeyModifiers != Windows.System.VirtualKeyModifiers.None) return;
        e.Handled = true;
        if (frozen >= 0) Fit();

        // Тачпад присылает доли щелчка: копим до целой строки.
        wheel -= properties.MouseWheelDelta * (double)WheelRows() / Notch;
        int rows = (int)wheel;
        if (rows == 0) return;
        wheel -= rows;
        int last = Math.Max(0, List.Items.Count - Count(step));
        target = Math.Clamp(target + rows, 0, last);
        ScrollToTarget();
    }

    // Длительность своей анимации ScrollViewer не задаётся, а она резковата.
    private void ScrollToTarget()
    {
        if (!Motion.Enabled)
        {
            scroll.ChangeView(null, target * step, null, true);
            return;
        }
        from = scroll.VerticalOffset;
        if (run is null) CompositionTarget.Rendering += OnFrame;
        run = Stopwatch.StartNew();
    }

    private void OnFrame(object sender, object e)
    {
        double left = 1 - Math.Min(1, run.Elapsed.TotalMilliseconds / ScrollMs);
        double end = target * step;
        scroll.ChangeView(null, end + (from - end) * left * left * left, null, true);
        if (left == 0) StopScroll();
    }

    private void StopScroll()
    {
        if (run is null) return;
        CompositionTarget.Rendering -= OnFrame;
        run = null;
    }

    /// <summary>Сколько строк за щелчок колеса выбрано в Windows; «по экрану» приходит как −1.</summary>
    private int WheelRows()
    {
        int page = Count(step);
        return SystemParametersInfo(SpiGetWheelScrollLines, 0, out int lines, 0) && lines != 0 ? lines < 0 ? page : Math.Min(lines, page) : 3;
    }

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint parameter, out int value, uint flags);
}
