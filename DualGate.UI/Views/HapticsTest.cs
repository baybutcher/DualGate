using DS4Windows;
using DualGate.Controls;
using DualGate.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace DualGate.Views;

/// <summary>Что сейчас делают адаптивные курки и откуда идёт подробная вибрация. Видно и без DualSense.</summary>
public sealed partial class HapticsTest : UserControl, ITestTab
{
    private readonly TriggerCurve[] curves = new TriggerCurve[2];
    private readonly TextBlock[] effects = new TextBlock[2], owners = new TextBlock[2];
    private readonly Meter[] levels = new Meter[6];
    private const double Gap = 12, MaxPageHeight = 470;
    private readonly InfoBar hint = new() { IsClosable = false, IsOpen = true, Message = Loc.Get("Ui.HxTestNoGame"), Margin = new Thickness(0, 0, 0, Gap) };
    private HapticsPlayer player;

    public HapticsTest()
    {
        var triggers = new Grid { ColumnSpacing = 12 };
        for (int side = 0; side < 2; side++)
        {
            triggers.ColumnDefinitions.Add(new ColumnDefinition());
            var title = Text("BodyStrongTextBlockStyle");
            title.Text = side == 0 ? "L2" : "R2";
            effects[side] = Text("BodyTextBlockStyle");
            owners[side] = Text("SecondaryTextStyle");
            curves[side] = new TriggerCurve(live: true, stretch: true);
            var card = Card(title, effects[side], owners[side], curves[side]);
            Grid.SetColumn(card, side);
            triggers.Children.Add(card);
        }

        var rows = new Grid { ColumnSpacing = 16 };
        rows.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        rows.ColumnDefinitions.Add(new ColumnDefinition());
        rows.ColumnDefinitions.Add(new ColumnDefinition());
        string[] names = ["Ui.HxFromGame", "Ui.HxFromSound", "Ui.HxMotors"];
        for (int row = 0; row < names.Length; row++)
        {
            rows.RowDefinitions.Add(new RowDefinition { MinHeight = 32 });
            var name = Text("BodyTextBlockStyle");
            name.Text = Loc.Get(names[row]);
            name.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetRow(name, row);
            rows.Children.Add(name);
            for (int side = 0; side < 2; side++)
            {
                var level = levels[row * 2 + side] = new Meter { Maximum = 1 };
                AutomationProperties.SetName(level, name.Text);
                Grid.SetRow(level, row);
                Grid.SetColumn(level, side + 1);
                rows.Children.Add(level);
            }
        }
        var heading = Text("BodyStrongTextBlockStyle");
        heading.Text = Loc.Get("Rumble");

        var vibration = Card(heading, rows);
        var page = new Grid { Margin = new Thickness(20, 0, 20, 20), VerticalAlignment = VerticalAlignment.Top, Children = { hint, triggers, vibration } };
        page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        page.RowDefinitions.Add(new RowDefinition { Height = new GridLength(3, GridUnitType.Star) });
        page.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2, GridUnitType.Star) });
        Grid.SetRow(triggers, 1);
        Grid.SetRow(vibration, 2);
        vibration.Margin = new Thickness(0, Gap, 0, 0);
        var scroll = new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
        // Плитки делят всю высоту окна, с подсказкой и без. В большом окне не растягиваем, как и тест вибрации.
        scroll.SizeChanged += (_, e) => page.MinHeight = Math.Clamp(e.NewSize.Height - 20, 0, MaxPageHeight);
        Content = scroll;
    }

    public FrameworkElement Action => null;

    public void Show(TestFrame frame)
    {
        player = Host.Hub.Haptics[frame.Slot];
        curves[0].Position = frame.Raw.L2 / 255.0;
        curves[1].Position = frame.Raw.R2 / 255.0;
        bool blocked = player?.GameCanSend != true;
        if (hint.IsOpen != blocked) (hint.IsOpen, hint.Visibility) = (blocked, blocked ? Visibility.Visible : Visibility.Collapsed);
        if (player is null) return;
        for (int side = 0; side < 2; side++)
        {
            var (owner, block) = player.Trigger(side);
            curves[side].Show(block);
            effects[side].Text = Loc.Get("Ui.HxKind" + TriggerBlock.KindOf(block));
            owners[side].Text = Loc.Get("Ui.HxOwner" + owner);
        }
        var (gameLeft, gameRight) = player.TakeGameLevel();
        var (soundLeft, soundRight) = player.TakeSoundLevel();
        Show(0, gameLeft, gameRight);
        Show(1, soundLeft, soundRight);
        Show(2, frame.Device.LeftHeavySlowRumble / 255.0, frame.Device.RightLightFastRumble / 255.0);
    }

    public void Stop() => player = null;

    // Пик держим и плавно опускаем: пакеты приходят реже кадров, и полоса мигала бы.
    private void Show(int row, double left, double right)
    {
        const double fall = 0.85;
        levels[row * 2].Value = Math.Max(left, levels[row * 2].Value * fall);
        levels[row * 2 + 1].Value = Math.Max(right, levels[row * 2 + 1].Value * fall);
    }

    private static TextBlock Text(string style) => new() { Style = (Style)Application.Current.Resources[style] };

    private static Border Card(params UIElement[] children)
    {
        // Последнему достаётся вся оставшаяся высота
        var panel = new Grid { RowSpacing = 2 };
        foreach (var child in children)
        {
            Grid.SetRow((FrameworkElement)child, panel.Children.Count);
            panel.RowDefinitions.Add(new RowDefinition { Height = panel.Children.Count == children.Length - 1 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            panel.Children.Add(child);
        }
        return new Border { Style = (Style)Application.Current.Resources["CardStyle"], Child = panel };
    }
}
