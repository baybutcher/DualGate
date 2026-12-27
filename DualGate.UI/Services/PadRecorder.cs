using DS4Windows;

namespace DualGate.Services;

/// <summary>
/// Запоминает сочетание кнопок, нажатое на любом подключённом контроллере. Пока идёт запись, ядро не выполняет
/// ни особых действий, ни назначений профиля. Новое нажатие после того, как всё отпустили, начинает сочетание заново.
/// </summary>
public sealed class PadRecorder
{
    private readonly IReadOnlyList<DS4Controls> controls;
    private readonly Action<List<DS4Controls>> changed;
    private readonly Action stopped;
    private readonly UiTimer timer;
    private readonly DS4StateFieldMapping fields = new();
    private readonly HashSet<DS4Controls> ignored = [];
    private readonly List<DS4Controls> combo = [];
    private bool held;

    /// <param name="controls">Какие кнопки замечать.</param>
    /// <param name="changed">Сочетание поменялось; кнопки в порядке нажатия.</param>
    /// <param name="stopped">Запись закончилась, в том числе сама, когда окно потеряло фокус.</param>
    public PadRecorder(IEnumerable<DS4Controls> controls, Action<List<DS4Controls>> changed, Action stopped)
    {
        this.controls = controls.ToList();
        this.changed = changed;
        this.stopped = stopped;
        timer = new UiTimer(TimeSpan.FromMilliseconds(15), Read);
    }

    public static bool CanRecord => Host.Hub.running && Slots().Any();

    public bool IsRecording => timer.IsRunning;

    public void Start()
    {
        if (IsRecording) return;
        combo.Clear();
        held = false;
        InputLock.Take();
        ignored.Clear();
        ignored.UnionWith(Pressed()); // уже зажатое в сочетание не берём, пока не отпустят
        timer.Start();
    }

    public void Stop()
    {
        if (!IsRecording) return;
        timer.Stop();
        InputLock.Release();
        stopped();
    }

    private void Read()
    {
        if (App.Current.Window is not { IsActive: true } || !CanRecord)
        {
            Stop();
            return;
        }
        var pressed = Pressed();
        ignored.IntersectWith(pressed);
        pressed.ExceptWith(ignored);
        if (pressed.Count > 0 && !held) combo.Clear();
        held = pressed.Count > 0;
        int before = combo.Count;
        combo.AddRange(controls.Where(c => pressed.Contains(c) && !combo.Contains(c)));
        if (combo.Count > before) changed(combo);
    }

    private static IEnumerable<int> Slots() => Enumerable.Range(0, ControlService.CURRENT_DS4_CONTROLLER_LIMIT).Where(i => Host.Hub.DS4Controllers[i] is not null);

    /// <summary>Зажата ли хоть одна кнопка, курок или стик хоть на одном контроллере.</summary>
    public static bool AnyPressed() => CanRecord && any.Pressed().Count > 0;

    private static readonly PadRecorder any = new(Enumerable.Range((int)DS4Controls.LXNeg, DS4Controls.GyroXPos - DS4Controls.LXNeg).Select(i => (DS4Controls)i), null, null);

    private HashSet<DS4Controls> Pressed()
    {
        var result = new HashSet<DS4Controls>();
        foreach (int slot in Slots())
        {
            fields.PopulateFieldMapping(Host.Hub.getDS4State(slot), Host.Hub.ExposedState[slot], Host.Hub.touchPad[slot]);
            result.UnionWith(controls.Where(IsPressed));
        }
        return result;
    }

    // Пороги те же, что у особых действий в ядре (Mapping.getBoolSpecialActionMapping).
    private bool IsPressed(DS4Controls control)
    {
        int at = (int)control;
        return DS4StateFieldMapping.mappedType[at] switch
        {
            DS4StateFieldMapping.ControlType.Button or DS4StateFieldMapping.ControlType.Touch => fields.buttons[at],
            DS4StateFieldMapping.ControlType.Trigger => fields.triggers[at] > 100,
            DS4StateFieldMapping.ControlType.AxisDir => control is DS4Controls.LXNeg or DS4Controls.LYNeg or DS4Controls.RXNeg or DS4Controls.RYNeg
                ? fields.axisdirs[at] < 128 - 55
                : fields.axisdirs[at] > 128 + 55,
            _ => false,
        };
    }
}
