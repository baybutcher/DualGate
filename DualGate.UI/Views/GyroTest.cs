using System.Diagnostics;
using System.Numerics;
using DS4Windows;
using DualGate.Controls;
using DualGate.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;

namespace DualGate.Views;

/// <summary>Тест гироскопа: модель повторяет движения контроллера, рядом показания датчиков.</summary>
public sealed partial class GyroTest : UserControl, ITestTab
{
    private const string Ns = "xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'";

    /// <summary>
    /// Положение контроллера по гироскопу. Наклон понемногу поправляется по акселерометру, он знает, где низ.
    /// Поворот вокруг вертикали поправить нечем, поэтому со временем он уплывает.
    /// Оси: X вправо, Y вверх из лицевой стороны, Z к игроку; вращение против часовой стрелки.
    /// </summary>
    private sealed class Attitude
    {
        private const float Correction = 0.02f;
        private Quaternion rotation;
        private bool known;

        public Matrix4x4 Matrix => Matrix4x4.CreateFromQuaternion(rotation);

        public void Reset() => known = false;

        /// <param name="speed">Градусы в секунду.</param>
        /// <param name="up">Показания акселерометра, g: в покое смотрят вверх.</param>
        public void Update(Vector3 speed, Vector3 up, float seconds)
        {
            float angle = speed.Length() * MathF.PI / 180 * seconds;
            if (known && angle > 0) rotation *= Quaternion.CreateFromAxisAngle(Vector3.Normalize(speed), angle);
            else if (!known) rotation = Quaternion.Identity;

            // При тряске и рывках акселерометр показывает не только притяжение.
            if (up.Length() is > 0.8f and < 1.2f)
            {
                var now = Vector3.Transform(Vector3.Normalize(up), rotation);
                var axis = Vector3.Cross(now, Vector3.UnitY);
                float error = MathF.Atan2(axis.Length(), now.Y);
                if (axis.Length() > 1e-4f)
                    rotation = Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), known ? error * Correction : error) * rotation;
                known = true;
            }
            rotation = Quaternion.Normalize(rotation);
        }
    }

    /// <summary>Строка датчика: полоса растёт от середины в сторону знака.</summary>
    private sealed class Axis
    {
        private readonly Meter bar;
        private readonly TextBlock text;
        private readonly string format;

        public Grid Root { get; }

        public Axis(string key, double limit, string format)
        {
            this.format = format;
            Root = (Grid)XamlReader.Load($$"""
                <Grid {{Ns}} ColumnDefinitions="136,*,76" Height="24">
                    <TextBlock Text="{{Loc.Get(key)}}" VerticalAlignment="Center" Foreground="{ThemeResource TextFillColorSecondaryBrush}" />
                    <Rectangle Grid.Column="1" Width="1" Height="10" HorizontalAlignment="Center" Fill="{ThemeResource ControlStrongStrokeColorDefaultBrush}" />
                    <TextBlock x:Name="Value" Grid.Column="2" HorizontalAlignment="Right" VerticalAlignment="Center" />
                </Grid>
                """);
            text = (TextBlock)Root.FindName("Value");
            bar = new Meter { Minimum = -limit, Maximum = limit };
            Grid.SetColumn(bar, 1);
            Root.Children.Add(bar);
        }

        public void Show(double value)
        {
            bar.Value = value;
            string shown = string.Format(Loc.Numbers, format, value);
            if (text.Text != shown) text.Text = shown;
        }
    }

    private const int StillFrames = 60;
    /// <summary>Разброс показаний лежащего контроллера и скорость, с которой гироскоп уже заметно уплывает, °/с.</summary>
    private const float StillRange = 3, DriftSpeed = 1;

    private readonly GamepadModel model = new();
    private readonly Attitude attitude = new();
    private readonly Stopwatch time = new();
    private readonly Queue<Vector3> recent = new();
    private readonly Axis[] gyro =
    [
        new("Ui.MovePitch", 500, Loc.Get("Ui.DegreesPerSecond")), new("Ui.MoveYaw", 500, Loc.Get("Ui.DegreesPerSecond")), new("Ui.MoveRoll", 500, Loc.Get("Ui.DegreesPerSecond")),
    ];
    private readonly Axis[] accel =
    [
        new("Ui.AccelX", 2, "{0:+0.00;-0.00;0.00} g"), new("Ui.AccelY", 2, "{0:+0.00;-0.00;0.00} g"), new("Ui.AccelZ", 2, "{0:+0.00;-0.00;0.00} g"),
    ];
    private readonly TextBlock angles, status;
    private DS4Device device;
    private bool skip;

    public FrameworkElement Action { get; }

    public GyroTest()
    {
        var calibrate = new Button { Content = Loc.Get("Ui.Calibrate") };
        ToolTipService.SetToolTip(calibrate, Loc.Get("Ui.GyroCalibrationNote"));
        calibrate.Click += (_, _) => device?.SixAxis.ResetContinuousCalibration();
        var level = new Button { Content = Loc.Get("Ui.GyroLevel") };
        ToolTipService.SetToolTip(level, Loc.Get("Ui.GyroLevelTip"));
        level.Click += (_, _) => attitude.Reset();
        Action = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { level, calibrate } };

        var root = (Grid)XamlReader.Load($$"""
            <Grid {{Ns}} Margin="20,0,20,20">
                <Grid ColumnDefinitions="*,*" ColumnSpacing="12" MaxWidth="1000" MaxHeight="465">
                    <Border Style="{StaticResource CardStyle}">
                        <Grid RowDefinitions="*,Auto,Auto" RowSpacing="8">
                            <Grid x:Name="Place" Margin="-12,-12,-12,0" />
                            <TextBlock x:Name="Angles" Grid.Row="1" HorizontalAlignment="Center" TextAlignment="Center" FontFamily="Consolas" TextWrapping="Wrap" />
                            <TextBlock x:Name="Status" Grid.Row="2" MinHeight="40" HorizontalAlignment="Center" TextAlignment="Center" TextWrapping="Wrap" Foreground="{ThemeResource TextFillColorSecondaryBrush}" />
                        </Grid>
                    </Border>
                    <Grid Grid.Column="1" RowDefinitions="*,*" RowSpacing="12">
                        <Border Style="{StaticResource CardStyle}"><Grid><TextBlock Text="{{Loc.Get("Ui.Gyroscope")}}" Style="{StaticResource BodyStrongTextBlockStyle}" /><StackPanel x:Name="Gyro" Spacing="8" VerticalAlignment="Bottom" /></Grid></Border>
                        <Border Grid.Row="1" Style="{StaticResource CardStyle}"><Grid><TextBlock Text="{{Loc.Get("Ui.Accelerometer")}}" Style="{StaticResource BodyStrongTextBlockStyle}" /><StackPanel x:Name="Accel" Spacing="8" VerticalAlignment="Bottom" /></Grid></Border>
                    </Grid>
                </Grid>
            </Grid>
            """);
        ((Grid)root.FindName("Place")).Children.Add(model.Root);
        (angles, status) = ((TextBlock)root.FindName("Angles"), (TextBlock)root.FindName("Status"));
        foreach (var axis in gyro) ((StackPanel)root.FindName("Gyro")).Children.Add(axis.Root);
        foreach (var axis in accel) ((StackPanel)root.FindName("Accel")).Children.Add(axis.Root);
        Content = root;
    }

    public void Show(TestFrame frame)
    {
        device = frame.Device;
        var motion = frame.Raw.Motion;
        double[] speeds = [motion.angVelPitch, motion.angVelYaw, motion.angVelRoll], forces = [motion.accelXG, motion.accelYG, motion.accelZG];
        for (int i = 0; i < 3; i++)
        {
            gyro[i].Show(speeds[i]);
            accel[i].Show(forces[i]);
        }

        // Ядро меняет знаки части осей, для модели возвращаем их к осям самого датчика.
        var speed = new Vector3((float)speeds[0], -(float)speeds[1], -(float)speeds[2]);
        var up = new Vector3(-(float)forces[0], -(float)forces[1], (float)forces[2]);
        float seconds = Math.Min(0.1f, (float)time.Elapsed.TotalSeconds);
        time.Restart();
        attitude.Update(speed, up, seconds);

        var matrix = attitude.Matrix;
        // Модель рисует процессор: 30 кадров в секунду хватает для плавности, а наклон считается на всех 60.
        if (!skip) model.Show(matrix);
        skip = !skip;
        var right = Vector3.TransformNormal(Vector3.UnitX, matrix);
        var nose = Vector3.TransformNormal(-Vector3.UnitZ, matrix);
        string text = $"{Loc.Get("Ui.MovePitch")} {Degrees(MathF.Asin(Math.Clamp(nose.Y, -1, 1)))}°   "
            + $"{Loc.Get("Ui.MoveYaw")} {Degrees(MathF.Atan2(nose.X, -nose.Z))}°   "
            + $"{Loc.Get("Ui.MoveRoll")} {Degrees(MathF.Asin(Math.Clamp(-right.Y, -1, 1)))}°";
        if (angles.Text != text) angles.Text = text;

        text = Status(speed, up);
        if (status.Text != text) status.Text = text;
    }

    public void Stop()
    {
        skip = false;
        attitude.Reset();
        recent.Clear();
        time.Reset();
    }

    private string Status(Vector3 speed, Vector3 up)
    {
        recent.Enqueue(speed);
        if (recent.Count > StillFrames) recent.Dequeue();
        if (up == Vector3.Zero) return Loc.Get("Ui.GyroNone");

        Vector3 least = speed, most = speed, sum = default;
        foreach (var value in recent)
        {
            least = Vector3.Min(least, value);
            most = Vector3.Max(most, value);
            sum += value;
        }
        var range = most - least;
        bool waiting = device.SixAxis.WaitingForRest;
        if (recent.Count < StillFrames || Math.Max(range.X, Math.Max(range.Y, range.Z)) > StillRange) return Loc.Get(waiting ? "Ui.GyroWait" : "Ui.GyroMove");
        if (waiting) return Loc.Get("Ui.Calibrating");
        float drift = (sum / recent.Count).Length();
        // Столько неподвижный датчик не покажет: контроллер просто ровно поворачивают.
        if (drift > 20) return Loc.Get("Ui.GyroMove");
        return Loc.Format(drift < DriftSpeed ? "Ui.GyroStill" : "Ui.GyroDrifts", drift);
    }

    private static int Degrees(float radians) => (int)MathF.Round(radians * 180 / MathF.PI);
}
