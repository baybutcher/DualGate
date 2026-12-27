using DS4Windows;
using DualGate.Controls;
using DualGate.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace DualGate.Views;

/// <summary>Тест вибрации: ручной режим и проверка моторов по шагам (кнопка в шапке). Управлять можно и кнопками самого геймпада.</summary>
public sealed partial class RumbleTest : UserControl, ITestTab
{
    private const double StepSeconds = 1.5, ManualSeconds = 30, MaxPageHeight = 470;
    // Наименьшая высота вкладки и высота, с которой ползунки помещаются друг под другом.
    private const double MinPageHeight = 387, TallPageHeight = 455;
    private const double MinAnswer = 42, MaxAnswer = 54;

    /// <summary>Режимы: шаги по порядку, по кругу. Длительность — мс, сила — доля от заданной ползунком.</summary>
    private static readonly (string Name, (int Ms, double Heavy, double Light)[] Steps)[] patterns =
    [
        ("Steady", [(1000, 1, 1)]),
        ("Beat", [(150, 1, 1), (150, 0, 0)]),
        ("Heart", [(110, 1, 0), (90, 0, 0), (130, 0.6, 0.3), (620, 0, 0)]),
        ("Ramp", [.. Enumerable.Range(1, 10).Select(i => (300, i / 10.0, i / 10.0))]),
        ("Sides", [(350, 1, 0), (120, 0, 0), (350, 0, 1), (120, 0, 0)]),
        ("Hit", [(90, 1, 1), (110, 0.75, 0.75), (110, 0.5, 0.5), (110, 0.3, 0.3), (110, 0.15, 0.15), (110, 0.05, 0.05)]),
    ];

    private readonly Button check = new();
    private readonly RumblePlayer player = new();
    private readonly MotorResult[] results = new MotorResult[2];
    /// <summary>Мотор, который проверяется: 0 — левый, 1 — правый, -1 — проверка не идёт.</summary>
    private int step = -1;
    private bool triggers;
    /// <summary>Когда включён нынешний режим (секунды); NaN — только что сменили, начать сначала.</summary>
    private double modeStart;
    private DS4State before;
    private DS4Device device;

    public RumbleTest()
    {
        InitializeComponent();
        foreach (var (name, _) in patterns) Patterns.Items.Add(new SelectorBarItem { Text = Loc.Get("Ui.Rumble" + name) });
        Patterns.SelectedItem = Patterns.Items[0];
        check.Click += (_, _) => { if (step < 0) Begin(0); else Cancel(); };
        HeavyCard.Click += () => Feel(0);
        LightCard.Click += () => Feel(1);
        player.Finished += Refresh;
        // Те же кнопки геймпада Windows может прислать как перемещение по окну: двойное действие не нужно.
        PreviewKeyDown += SkipGamepad;
        check.PreviewKeyDown += SkipGamepad;
        Unloaded += (_, _) => Stop();
        Label(PadModel.DualShock4);
        Refresh();
    }

    public FrameworkElement Action => check;

    public void Show(TestFrame frame)
    {
        if (device != frame.Device) Label(PadModels.For(device = frame.Device));
        player.Show(frame.Device);
        HeavyCard.Show(frame.Device.LeftHeavySlowRumble);
        LightCard.Show(frame.Device.RightLightFastRumble);
        Keys(frame.Raw);
        Squeeze(frame.Raw);
    }

    /// <summary>Кнопки подписываем так, как на самом контроллере.</summary>
    private void Label(PadModel model)
    {
        foreach (var sign in new[] { CrossSign, CircleSign, SquareSign, TriangleSign, ToggleSign }) sign.Model = model;
        StepL1.Text = ModeL1.Text = model.NameOf(DS4Controls.L1);
        StepR1.Text = ModeR1.Text = model.NameOf(DS4Controls.R1);
        HeavyCard.Key = model.NameOf(DS4Controls.L2);
        LightCard.Key = model.NameOf(DS4Controls.R2);
        ToolTipService.SetToolTip(ToggleButton, Loc.Get("Ui.RumbleManualTip").Replace("L2", HeavyCard.Key).Replace("R2", LightCard.Key));
    }

    public void Stop()
    {
        player.Stop();
        triggers = false;
        before = null;
        step = -1;
        Array.Clear(results);
        Refresh();
    }

    private void Keys(DS4State now)
    {
        // Первый кадр только запоминаем: кнопку могли нажать ещё до открытия вкладки.
        if (before is not null)
        {
            if (step < 0)
            {
                if (now.Cross && !before.Cross) Toggle();
                if (now.L1 && !before.L1) NextPattern(-1);
                if (now.R1 && !before.R1) NextPattern(1);
            }
            else if (!player.IsPlaying)
            {
                if (now.Cross && !before.Cross) Answer(MotorResult.Clear);
                else if (now.Circle && !before.Circle) Answer(MotorResult.Weak);
                else if (now.Square && !before.Square) Answer(MotorResult.Rattle);
                else if (now.Triangle && !before.Triangle) Answer(MotorResult.Nothing);
                else if (now.L1 && !before.L1 && step > 0) Begin(0);
                else if (now.R1 && !before.R1) Begin(step);
            }
        }
        before ??= new DS4State();
        now.CopyTo(before);
    }

    /// <summary>Курок ведёт свой мотор: чем сильнее нажат, тем сильнее вибрация.</summary>
    private void Squeeze(DS4State now)
    {
        if (player.IsPlaying) return;
        bool pressed = now.L2 > 0 || now.R2 > 0;
        if (pressed || triggers) player.Set(now.L2 / 255.0, now.R2 / 255.0);
        triggers = pressed;
    }

    /// <summary>Мотор отдельно, по нажатию на его карточку.</summary>
    private void Feel(int motor)
    {
        if (step >= 0) return;
        player.Play(_ => Only(motor), StepSeconds);
        Refresh();
    }

    private void Begin(int motor)
    {
        if (motor == 0 && step < 0) Array.Clear(results);
        step = motor;
        results[motor] = MotorResult.None;
        player.Play(_ => Only(motor), StepSeconds);
        Refresh();
    }

    private void Answer(MotorResult result)
    {
        results[step] = result;
        if (step == 0)
        {
            Begin(1);
            return;
        }
        step = -1;
        Refresh();
    }

    private void Toggle()
    {
        if (player.IsPlaying) player.Stop();
        else
        {
            modeStart = 0;
            player.Play(t =>
            {
                if (double.IsNaN(modeStart)) modeStart = t;
                var (heavy, light) = At(patterns[Math.Max(0, Patterns.Items.IndexOf(Patterns.SelectedItem))].Steps, t - modeStart);
                return (heavy * HeavyPower.Value / 100, light * LightPower.Value / 100);
            }, ManualSeconds);
        }
        Refresh();
    }

    private void NextPattern(int shift)
    {
        int index = Patterns.Items.IndexOf(Patterns.SelectedItem) + shift;
        Patterns.SelectedItem = Patterns.Items[(index + patterns.Length) % patterns.Length];
    }

    private void Refresh()
    {
        bool running = step >= 0, done = !running && results[1] != MotorResult.None;
        StepsCard.Visibility = Visible(running);
        ManualCard.Visibility = Visible(!running);
        TipText.Text = Loc.Get(running ? "Ui.RumbleAnswerTip" : !done ? "Ui.MotorTip" : results.All(r => r == MotorResult.Clear) ? "Ui.RumbleAllGood" : "Ui.RumbleProblem");
        check.Content = Loc.Get(running ? "Cancel" : "Ui.RumbleBegin");
        ToggleText.Text = Loc.Get(player.IsPlaying ? "Ui.RumbleTurnOff" : "Ui.RumbleTurnOn");

        HeavyCard.Result = results[0];
        LightCard.Result = results[1];
        HeavyCard.IsChosen = step == 0;
        LightCard.IsChosen = step == 1;
        if (!running) return;

        StepText.Text = Loc.Format("Ui.RumbleStep", step + 1, 2);
        FocusText.Text = Loc.Get(step == 0 ? "Ui.MotorLeftFocus" : "Ui.MotorRightFocus");
        FeelNow.Visibility = Visible(player.IsPlaying);
        Question.Visibility = Visible(!player.IsPlaying);
        RepeatButton.IsEnabled = ClearAnswer.IsEnabled = WeakAnswer.IsEnabled = RattleAnswer.IsEnabled = NothingAnswer.IsEnabled = !player.IsPlaying;
        CrossSign.Opacity = CircleSign.Opacity = SquareSign.Opacity = TriangleSign.Opacity = player.IsPlaying ? 0.4 : 1;
        BackButton.IsEnabled = step > 0 && !player.IsPlaying;
    }

    private void OnPatternChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        string name = "Ui.Rumble" + patterns[Math.Max(0, sender.Items.IndexOf(sender.SelectedItem))].Name;
        PatternText.Text = Loc.Get(name + "Hint");
        modeStart = double.NaN;
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        double height = Math.Clamp(e.NewSize.Height - 20, 0, MaxPageHeight);
        Body.MinHeight = height;
        foreach (var answer in Answers.Children.OfType<Button>()) answer.MinHeight = Math.Clamp(MinAnswer + (height - MinPageHeight) / 2, MinAnswer, MaxAnswer);

        bool tall = height >= TallPageHeight;
        Grid.SetColumnSpan(HeavyPower, tall ? 2 : 1);
        Grid.SetColumnSpan(LightPower, tall ? 2 : 1);
        Grid.SetColumn(LightPower, tall ? 0 : 1);
        Grid.SetRow(LightPower, tall ? 1 : 0);
    }

    private void OnRepeat(object sender, RoutedEventArgs e) => Begin(step);
    private void OnBack(object sender, RoutedEventArgs e) => Begin(0);
    private void OnToggle(object sender, RoutedEventArgs e) => Toggle();
    private void OnClear(object sender, RoutedEventArgs e) => Answer(MotorResult.Clear);
    private void OnWeak(object sender, RoutedEventArgs e) => Answer(MotorResult.Weak);
    private void OnRattle(object sender, RoutedEventArgs e) => Answer(MotorResult.Rattle);
    private void OnNothing(object sender, RoutedEventArgs e) => Answer(MotorResult.Nothing);

    private static void SkipGamepad(object sender, KeyRoutedEventArgs e) =>
        e.Handled |= e.Key is >= VirtualKey.GamepadA and <= VirtualKey.GamepadRightThumbstickLeft;

    private void Cancel()
    {
        player.Stop();
        step = -1;
        Array.Clear(results);
        Refresh();
    }

    private static (double Heavy, double Light) At((int Ms, double Heavy, double Light)[] steps, double seconds)
    {
        double left = seconds * 1000 % steps.Sum(s => s.Ms);
        foreach (var (ms, heavy, light) in steps)
        {
            if (left < ms) return (heavy, light);
            left -= ms;
        }
        return (0, 0);
    }

    private static (double, double) Only(int motor) => motor == 0 ? (1, 0) : (0, 1);
    private static Visibility Visible(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
}
