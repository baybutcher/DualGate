using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using DS4Windows.InputDevices;

namespace DS4Windows
{
    public delegate void GameTriggerHandler(int side, byte[] block);

    /// <summary>Sound the game plays through the DualSense: 48 kHz, 16 bits, 4 channels. The last two are vibration.</summary>
    public delegate void GameSoundHandler(ReadOnlySpan<byte> frames);

    /// <summary>Virtual controller that receives what only a DualSense can: trigger effects and vibration as sound.</summary>
    public interface IDualSenseFeedback
    {
        /// <summary>Side 0 is L2, 1 is R2.</summary>
        event GameTriggerHandler TriggerReceived;
        event GameSoundHandler SoundReceived;
        /// <summary>The same class serves other controllers as well.</summary>
        bool IsDualSense { get; }
        bool HasSound { get; }
    }

    public enum TriggerOwner { None, Game, Profile, Rumble, Mod }

    /// <summary>
    /// Adaptive triggers and detailed vibration of one connected controller. A DualSense plays the vibration as it is,
    /// for others it is reduced to two motors the way hbashton/DS4Windows does it.
    /// </summary>
    public sealed class HapticsPlayer : IDisposable
    {
        private const int PacketFrames = 64; // 21.3 ms at 3 kHz, two frames of the Bluetooth report
        private const int RingStart = 96, RingLimit = 300;
        private const int LinkInterval = 200;
        private const int GameQuietMs = 5000, RumbleQuietMs = 300;
        private const float GameLoud = 0.02f;
        private const double HeavyHz = 60, LightHz = 160, CrossFeed = 0.3;
        private const int MinimumMotor = 8, MotorStep = 4;

        private readonly ControlService hub;
        private readonly int slot;
        private readonly DS4Device device;
        private readonly DualSenseDevice dualSense;
        private readonly HapticsSettings settings;
        private readonly Thread thread;
        private readonly AutoResetEvent wake = new(false);
        private volatile bool stop;

        private readonly HapticsRing game = new(RingStart, RingLimit), sound = new(RingStart, RingLimit);
        private IDualSenseFeedback source;
        private long lastGameSound;
        private int gameSkipped;
        private float gameLeft, gameRight;

        private readonly object soundLock = new();
        private SoundCapture capture;
        private SoundHaptics converter;
        private (int Process, bool Except) captured;
        private int waitingForeground;

        private WiredHaptics wired;

        private readonly object motorLock = new();
        private byte classicLight, classicHeavy, shownLight, shownHeavy;
        private bool playing, rumbleOfGame, replaced;
        private long lastRumble;

        private double toneHeavy, toneLight, phaseHeavy, phaseLight;

        private readonly object triggerLock = new();
        private readonly byte[][] gameTriggers = new byte[2][], modTriggers = new byte[2][], lastEffects = new byte[2][], sentTriggers = new byte[2][];
        private byte[][] testTriggers;
        private readonly TriggerOwner[] owners = new TriggerOwner[2];

        /// <summary>Starts the player for the slot or tells the running one that the profile has changed.</summary>
        internal static void Attach(ControlService hub, int slot, DS4Device device)
        {
            if (slot >= hub.Haptics.Length) return;
            HapticsPlayer player = hub.Haptics[slot];
            if (player?.device != device)
            {
                player?.Dispose();
                hub.Haptics[slot] = player = new HapticsPlayer(hub, slot, device);
            }
            player.Refresh();
        }

        internal static void Detach(ControlService hub, int slot)
        {
            hub.Haptics[slot]?.Dispose();
            hub.Haptics[slot] = null;
            DS4LightBar.ModColor[slot] = null;
        }

        private HapticsPlayer(ControlService hub, int slot, DS4Device device)
        {
            (this.hub, this.slot, this.device) = (hub, slot, device);
            dualSense = device as DualSenseDevice;
            settings = Global.HapticsSettings[slot];
            settings.Changed += Refresh;
            thread = new Thread(Run) { IsBackground = true, Name = "Haptics", Priority = ThreadPriority.AboveNormal };
            thread.Start();
        }

        // ---- For the test page ----

        public (float Left, float Right) TakeGameLevel() => game.TakePeak();
        public (float Left, float Right) TakeSoundLevel() => sound.TakePeak();
        public (byte Heavy, byte Light) Motors => (shownHeavy, shownLight);

        /// <summary>The virtual controller can receive effects of a DualSense.</summary>
        public bool GameCanSend => source is not null;

        /// <summary>What the trigger does now.</summary>
        public (TriggerOwner Owner, byte[] Block) Trigger(int side)
        {
            lock (triggerLock) return (owners[side], sentTriggers[side]);
        }

        /// <summary>The last real effect of the game, null if there was none.</summary>
        public byte[] LastGameEffect(int side) => lastEffects[side];

        // ---- What comes in ----

        private void Refresh()
        {
            ApplyTriggers();
            wake.Set();
        }

        /// <summary>Usual rumble. Returns true if the motors are set here, together with the detailed vibration.</summary>
        /// <param name="ofGame">False for the rumble of an assigned button: it is not replaced and does not silence the sound.</param>
        internal bool Rumble(byte light, byte heavy, bool ofGame)
        {
            bool changed;
            lock (motorLock)
            {
                changed = (light, heavy) != (classicLight, classicHeavy);
                if (rumbleOfGame && (classicLight | classicHeavy) != 0) lastRumble = Environment.TickCount64;
                (classicLight, classicHeavy, rumbleOfGame) = (light, heavy, ofGame);
            }
            if (changed && RumbleMovesTriggers) ApplyTriggers();
            if (Smooth)
            {
                wake.Set();
                return true;
            }
            lock (motorLock)
            {
                if (Replaces && ofGame) return true;
                if (!playing) return false;
                if (dualSense is not null)
                {
                    dualSense.HapticsActive = (light | heavy) == 0;
                    return false;
                }
                SetMotors(light, heavy);
                return true;
            }
        }

        private void OnGameTrigger(int side, byte[] block)
        {
            lock (triggerLock)
            {
                if (gameTriggers[side].AsSpan().SequenceEqual(block)) return;
                bool real = TriggerBlock.KindOf(block) != TriggerKind.None;
                // Games turn effects off at the start as well. That does not mean they use them.
                if (!real && gameTriggers[side] is null) return;
                gameTriggers[side] = block;
                if (real) lastEffects[side] = block;
            }
            ApplyTriggers();
        }

        /// <summary>Effect of a game mod. It stands in for the effect of the game.</summary>
        internal void SetModTrigger(int side, byte[] block)
        {
            lock (triggerLock) modTriggers[side] = block;
            ApplyTriggers();
        }

        /// <summary>Effects being tried in the profile editor. Nothing else moves the triggers meanwhile. null and null end it.</summary>
        public void SetTest(ProfileTrigger left, ProfileTrigger right)
        {
            lock (triggerLock) testTriggers = left is null ? null : [Own(left), Own(right)];
            ApplyTriggers();
        }

        private static byte[] Own(ProfileTrigger trigger) => trigger.Effect == ProfileTriggerMode.Off ? null : trigger.Encode();

        internal void ResetMod()
        {
            lock (triggerLock) modTriggers[0] = modTriggers[1] = null;
            ApplyTriggers();
        }

        private void OnGameSound(ReadOnlySpan<byte> frames)
        {
            const int frameSize = 8, step = SoundHaptics.InputRate / HapticsRing.Rate;
            bool loud = false;
            foreach (var frame in MemoryMarshal.Cast<byte, long>(frames[..(frames.Length / frameSize * frameSize)]))
            {
                gameLeft += (short)(frame >> 32);
                gameRight += (short)(frame >> 48);
                if (++gameSkipped < step) continue;
                float left = gameLeft / step / 32768, right = gameRight / step / 32768;
                (gameSkipped, gameLeft, gameRight) = (0, 0, 0);
                loud |= Math.Abs(left) > GameLoud || Math.Abs(right) > GameLoud;
                game.Write(left, right);
            }
            if (!loud) return;
            Interlocked.Exchange(ref lastGameSound, Environment.TickCount64);
            if (!playing) wake.Set();
        }

        private void OnSound(ReadOnlySpan<float> frames)
        {
            lock (soundLock) converter?.Feed(frames, sound);
            if (!playing && sound.HasSound) wake.Set();
        }

        // ---- Triggers ----

        private bool RumbleMovesTriggers => settings.TriggerShake != TriggerShake.Off;

        private void ApplyTriggers()
        {
            lock (triggerLock)
            {
                for (int side = 0; side < 2; side++)
                {
                    var (owner, block) = Choose(side);
                    owners[side] = owner;
                    if (block is null ? sentTriggers[side] is null : sentTriggers[side].AsSpan().SequenceEqual(block)) continue;
                    sentTriggers[side] = block;
                    dualSense?.SetTriggerBlock(side == 0 ? TriggerId.LeftTrigger : TriggerId.RightTrigger, block);
                }
            }
        }

        /// <returns>null leaves the trigger without effects.</returns>
        private (TriggerOwner, byte[]) Choose(int side)
        {
            if (testTriggers is not null) return (TriggerOwner.Profile, testTriggers[side]);
            byte light, heavy;
            lock (motorLock) (light, heavy) = (classicLight, classicHeavy);
            if (settings.Shakes(side))
            {
                int level = Math.Max(heavy, light) * 8 / 256;
                if (level > 0) return (TriggerOwner.Rumble, TriggerBlock.Vibration(0, level + 1, light > heavy ? 60 : 30));
            }
            byte[] own = Own(side == 0 ? settings.LeftTrigger : settings.RightTrigger);
            byte[] fromMod = modTriggers[side], fromGame = fromMod ?? (settings.GameTriggers ? gameTriggers[side] : null);
            if (own is not null && (fromGame is null || settings.Priority == TriggerPriority.Profile)) return (TriggerOwner.Profile, own);
            if (fromGame is not null) return (fromMod is null ? TriggerOwner.Game : TriggerOwner.Mod, fromGame);
            return (TriggerOwner.None, null);
        }

        // ---- Vibration ----

        /// <summary>The usual rumble is played as sound.</summary>
        private bool Smooth => dualSense is not null && settings.SmoothRumble && CanPlay;

        /// <summary>The controller itself can play vibration as sound.</summary>
        private bool CanPlay => dualSense is not null && (dualSense.getConnectionType() == ConnectionType.BT || wired?.Works == true);

        /// <summary>The vibration from sound is used instead of any vibration of the game.</summary>
        private bool Replaces => settings.UseSound && settings.SoundMix == SoundMix.Replace && capture is { Error: null };

        /// <summary>Usual rumble that has to be felt.</summary>
        private (byte Light, byte Heavy) Usual => rumbleOfGame && Replaces ? default : (classicLight, classicHeavy);

        private bool GameVibrates
        {
            get
            {
                long now = Environment.TickCount64, sent = Interlocked.Read(ref lastGameSound), rumbled = Interlocked.Read(ref lastRumble);
                return settings.GameHaptics && sent != 0 && now - sent <= GameQuietMs
                    || rumbleOfGame && (classicLight | classicHeavy) != 0
                    || rumbled != 0 && now - rumbled <= RumbleQuietMs;
            }
        }

        private bool HasTone => Smooth && (Usual != default || toneHeavy > 0.002 || toneLight > 0.002);

        private void Run()
        {
            using var timer = new PreciseTimer();
            float[] left = new float[PacketFrames], right = new float[PacketFrames];
            long period = Stopwatch.Frequency * PacketFrames / HapticsRing.Rate, next = 0, linked = -LinkInterval;
            while (!stop)
            {
                if (Environment.TickCount64 - linked >= LinkInterval)
                {
                    linked = Environment.TickCount64;
                    Link();
                }
                if (!game.HasSound && !sound.HasSound && !HasTone)
                {
                    if (playing) Silence();
                    wake.WaitOne(LinkInterval);
                    next = 0;
                    continue;
                }
                playing = true;
                Render(left, right);
                Send(left, right);
                long now = Stopwatch.GetTimestamp();
                next = next == 0 || now - next > period * 2 ? now + period : next + period;
                timer.WaitUntil(next);
            }
            Silence();
        }

        private void Render(float[] left, float[] right)
        {
            Array.Clear(left);
            Array.Clear(right);
            bool useSound = sound.HasSound && settings.UseSound
                && (settings.SoundMix != SoundMix.WhenGameSilent || !GameVibrates);
            // The queues are emptied even if they are not used: old samples must not be played later.
            game.Mix(left, right, !settings.GameHaptics || Replaces ? 0 : settings.GameGain / 100f);
            sound.Mix(left, right, useSound ? 1 : 0);
            if (Smooth) AddTone(left, right);
            for (int i = 0; i < left.Length; i++)
            {
                left[i] = BassHaptics.SoftClip(left[i]);
                right[i] = BassHaptics.SoftClip(right[i]);
            }
        }

        /// <summary>RumbleEngine of ZerkSense5 (MIT): motors are replaced by two tones.</summary>
        private void AddTone(float[] left, float[] right)
        {
            var usual = Usual;
            double heavy = usual.Heavy / 255.0, light = usual.Light / 255.0, strength = settings.SmoothRumbleStrength / 100.0;
            for (int i = 0; i < left.Length; i++)
            {
                toneHeavy += (heavy - toneHeavy) * 0.07;
                toneLight += (light - toneLight) * 0.07;
                double low = Math.Sin(phaseHeavy) * toneHeavy, high = Math.Sin(phaseLight) * toneLight;
                phaseHeavy = (phaseHeavy + 2 * Math.PI * HeavyHz / HapticsRing.Rate) % (2 * Math.PI);
                phaseLight = (phaseLight + 2 * Math.PI * LightHz / HapticsRing.Rate) % (2 * Math.PI);
                left[i] += (float)((low + high * CrossFeed) * strength);
                right[i] += (float)((high + low * CrossFeed) * strength);
            }
        }

        private void Send(float[] left, float[] right)
        {
            if (CanPlay)
            {
                dualSense.HapticsActive = Smooth || Usual == default;
                if (Smooth && (device.RightLightFastRumble | device.LeftHeavySlowRumble) != 0) device.setRumble(0, 0);
                if (wired is not null) wired.Write(left, right);
                else dualSense.WriteHaptics(left, right);
                return;
            }
            // DualSenseHapticsTranslator of hbashton/DS4Windows (GPL-3): loudness is the heavy motor, sharpness is the light one.
            double squares = 0, changes = 0;
            for (int i = 0; i < left.Length; i++)
            {
                squares += left[i] * left[i] + right[i] * right[i];
                if (i > 0) changes += Math.Abs(left[i] - left[i - 1]) + Math.Abs(right[i] - right[i - 1]);
            }
            double heavy = Math.Sqrt(squares / (2 * left.Length)) * 1.45, light = changes / (4 * (left.Length - 1)) * 2.1;
            uint boost = Global.getRumbleBoost(slot);
            (byte lightMotor, byte heavyMotor) = (Motor(light, boost), Motor(heavy, boost));
            if (Global.InverseRumbleMotors[slot]) (lightMotor, heavyMotor) = (heavyMotor, lightMotor);
            lock (motorLock)
            {
                var usual = Usual;
                SetMotors(Math.Max(lightMotor, usual.Light), Math.Max(heavyMotor, usual.Heavy));
            }
        }

        private static byte Motor(double power, uint boost)
        {
            int value = (int)Math.Min(255, power * 255 * boost / 100);
            return (byte)(value < MinimumMotor ? 0 : value);
        }

        private void SetMotors(byte light, byte heavy)
        {
            // Small changes cannot be felt, and every one is a packet over Bluetooth.
            static bool Same(byte a, byte b) => a == b || a != 0 && b != 0 && Math.Abs(a - b) < MotorStep;
            if (Same(light, shownLight) && Same(heavy, shownHeavy)) return;
            (shownLight, shownHeavy) = (light, heavy);
            device.setRumble(light, heavy);
        }

        private void Silence()
        {
            lock (motorLock)
            {
                playing = false;
                if (dualSense is not null) dualSense.HapticsActive = false;
                var usual = Usual;
                if ((shownLight, shownHeavy) != usual && (shownLight | shownHeavy) != 0) device.setRumble(usual.Light, usual.Heavy);
                shownLight = shownHeavy = 0;
            }
        }

        // ---- Connections ----

        /// <summary>The virtual controller, the program that plays and the profile change on their own, so they are checked regularly.</summary>
        private void Link()
        {
            var current = Global.EnableOutputDataToDS4[slot] ? (hub.outputDevices[slot] as DS4OutDevice)?.cont as IDualSenseFeedback : null;
            if (current?.IsDualSense != true) current = null;
            if (current != source)
            {
                Unlink();
                source = current;
                if (current is not null)
                {
                    current.TriggerReceived += OnGameTrigger;
                    current.SoundReceived += OnGameSound;
                }
                ApplyTriggers();
            }
            bool needWire = dualSense is not null && dualSense.getConnectionType() == ConnectionType.USB
                && (source is not null && settings.GameHaptics || settings.UseSound || settings.SmoothRumble);
            if (needWire) wired ??= WiredHaptics.Open(device.HidDevice.DevicePath);
            else if (wired is not null)
            {
                wired.Dispose();
                wired = null;
            }
            LinkSound();
            ApplyReplacing();
        }

        /// <summary>The rumble that already goes on stops or comes back when the setting is changed.</summary>
        private void ApplyReplacing()
        {
            if (replaced == Replaces) return;
            replaced = !replaced;
            lock (motorLock)
            {
                // Otherwise the next packet does it.
                if (rumbleOfGame && !Smooth && (!playing || CanPlay)) device.setRumble(Usual.Light, Usual.Heavy);
            }
        }

        private void Unlink()
        {
            if (source is not null)
            {
                source.TriggerReceived -= OnGameTrigger;
                source.SoundReceived -= OnGameSound;
                source = null;
            }
            lock (triggerLock) gameTriggers[0] = gameTriggers[1] = lastEffects[0] = lastEffects[1] = null;
            game.Clear();
            lastGameSound = 0;
        }

        private void LinkSound()
        {
            var wanted = Wanted();
            if (!SoundHaptics.Fits(converter, settings))
            {
                lock (soundLock) converter = SoundHaptics.Create(settings);
                sound.Clear();
            }
            if (wanted == captured) return;
            capture?.Dispose();
            captured = wanted;
            sound.Clear();
            capture = wanted.Process == 0 ? null : new SoundCapture(wanted.Process, wanted.Except, OnSound);
        }

        /// <summary>Whose sound is needed. Process 0 means none.</summary>
        private (int Process, bool Except) Wanted()
        {
            if (!settings.UseSound || !Global.EnableOutputDataToDS4[slot]) return default;
            switch (settings.SoundSource)
            {
                case SoundSource.Foreground:
                    int active = ActiveProcess(false);
                    return active == 0 || active == Environment.ProcessId || !Settled(active) ? Alive() : (active, false);
                case SoundSource.FullScreen:
                    int game = ActiveProcess(true);
                    return Settled(game) ? (game, false) : Alive();
                default:
                    return (Environment.ProcessId, true);
            }
        }

        /// <summary>Switching windows takes a moment, so a new process has to be seen twice.</summary>
        private bool Settled(int process)
        {
            bool settled = process == captured.Process || process == waitingForeground;
            waitingForeground = process;
            return settled;
        }

        /// <summary>Process of the active window. 0 if there is none or it has to fill the screen and does not.</summary>
        private static int ActiveProcess(bool fullScreen)
        {
            IntPtr window = GetForegroundWindow();
            if (window == IntPtr.Zero || (fullScreen && !FillsScreen(window))) return 0;
            GetWindowThreadProcessId(window, out int process);
            return process;
        }

        private static bool FillsScreen(IntPtr window)
        {
            const int style = -16, caption = 0x00C00000;
            // With a hidden taskbar an ordinary maximized window covers the whole screen too, but it has a title.
            if (IsZoomed(window) && (GetWindowLong(window, style) & caption) == caption) return false;
            var name = new StringBuilder(32);
            GetClassName(window, name, name.Capacity);
            if (name.ToString() is "Progman" or "WorkerW") return false; // desktop
            var monitor = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (!GetWindowRect(window, out Rect bounds) || !GetMonitorInfo(MonitorFromWindow(window, 2), ref monitor)) return false;
            Rect screen = monitor.Screen;
            return bounds.Left <= screen.Left && bounds.Top <= screen.Top && bounds.Right >= screen.Right && bounds.Bottom >= screen.Bottom;
        }

        private (int Process, bool Except) Alive() => captured.Except || captured.Process == 0 || NameOf(captured.Process).Length == 0 ? default : captured;

        private static string NameOf(int id)
        {
            try
            {
                using var process = Process.GetProcessById(id);
                return process.ProcessName;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                return "";
            }
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out int process);

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo
        {
            public int Size;
            public Rect Screen, Work;
            public int Flags;
        }

        [DllImport("user32.dll")]
        private static extern bool IsZoomed(IntPtr window);

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr window, int index);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr window, StringBuilder name, int size);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr window, out Rect bounds);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr window, int nearest);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

        public void Dispose()
        {
            settings.Changed -= Refresh;
            stop = true;
            wake.Set();
            if (Thread.CurrentThread != thread) thread.Join(1000);
            Unlink();
            capture?.Dispose();
            wired?.Dispose();
        }
    }
}
