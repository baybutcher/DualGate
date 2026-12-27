using DS4Windows;
using DualGate.Controls;
using DualGate.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace DualGate.Views;

public sealed partial class ProfileEditor
{
    /// <summary>
    /// Проверка курков прямо из редактора: эффекты из таблицы включаются на контроллере, даже если профиль не применён.
    /// Крестик запускает, кружок останавливает.
    /// </summary>
    private sealed class TriggerTest
    {
        private readonly ProfileEditor editor;
        private readonly TriggerCurve[] curves;
        private readonly TextBlock text = new() { VerticalAlignment = VerticalAlignment.Center };
        private readonly PadKey sign = new();
        private readonly UiTimer timer;
        private HapticsPlayer player; // null — проверка не идёт
        private (bool Cross, bool Circle)? before;

        public Button Button { get; }

        /// <param name="view">Раздел: пока он на экране, работают кнопки контроллера.</param>
        public TriggerTest(ProfileEditor editor, FrameworkElement view, TriggerCurve[] curves)
        {
            (this.editor, this.curves) = (editor, curves);
            Button = new Button
            {
                Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { text, sign } },
            };
            Button.Click += (_, _) => { if (player is null) Start(); else Stop(); };
            ToolTipService.SetToolTip(Button, Loc.Get("Ui.HxTestTip"));
            timer = new UiTimer(TimeSpan.FromMilliseconds(1000 / 60.0), Read);
            view.Loaded += (_, _) =>
            {
                before = null;
                Read();
                timer.Start();
            };
            view.Unloaded += (_, _) =>
            {
                timer.Stop();
                Stop();
            };
            // Те же кнопки Windows может прислать как нажатие на то, что сейчас в фокусе.
            view.PreviewKeyDown += (_, e) => e.Handled |= e.Key is >= VirtualKey.GamepadA and <= VirtualKey.GamepadRightThumbstickLeft;
            Show();
        }

        private HapticsPlayer Current => editor.settings is { } s && s.FuncDevNum < Host.Hub.Haptics.Length ? Host.Hub.Haptics[s.FuncDevNum] : null;

        private void Start()
        {
            if (Current is not { } found) return;
            player = found;
            InputLock.Take(); // нажатия курков не должны щёлкать мышью
            Show();
            Read();
        }

        private void Stop()
        {
            if (player is null) return;
            player.SetTest(null, null);
            player = null;
            InputLock.Release();
            Show();
        }

        private void Show()
        {
            text.Text = Loc.Get(player is null ? "Ui.HxTestStart" : "Ui.HxTestStop");
            AutomationProperties.SetName(Button, text.Text);
            sign.Sign = player is null ? PadSign.Cross : PadSign.Circle;
            foreach (var curve in curves) curve.IsLive = player is not null;
        }

        private void Read()
        {
            var current = Current;
            Button.IsEnabled = current is not null;
            bool usable = Window.IsActive && editor.Visibility == Visibility.Visible;
            if (player is not null && (player != current || !usable)) Stop();
            if (current is null || !usable)
            {
                before = null; // нажатое сейчас — не команда нам
                return;
            }

            var state = Host.Hub.getDS4State(editor.settings.FuncDevNum);
            var now = (state.Cross, state.Circle);
            // Открыт список или вопрос — кнопки относятся к нему.
            if (before is { } was && VisualTreeHelper.GetOpenPopupsForXamlRoot(editor.XamlRoot).Count == 0)
            {
                if (player is null && now.Cross && !was.Cross) Start();
                else if (player is not null && now.Circle && !was.Circle) Stop();
            }
            before = now;
            if (player is null) return;
            player.SetTest(editor.Haptics.LeftTrigger, editor.Haptics.RightTrigger);
            curves[0].Position = state.L2 / 255.0;
            curves[1].Position = state.R2 / 255.0;
        }
    }
}
