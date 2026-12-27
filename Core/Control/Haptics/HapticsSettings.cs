using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

using System.Xml;
using System.Xml.Serialization;

namespace DS4Windows
{
    /// <summary>
    /// What the vibration is made of: a tone as loud as the bass, only its hits, all the sound, the bass itself.
    /// ZerkSense5 is the reference, its styles and values are the default. The last one is from hbashton/DS4Windows.
    /// </summary>
    public enum SoundStyle { Tone, Hits, Full, Bass }

    public enum TriggerPriority { Game, Profile }
    public enum SoundMix { WhenGameSilent, Mix, Replace }
    /// <summary>Full screen took the place of one chosen program, profiles keep the old name.</summary>
    public enum SoundSource { System, Foreground, [XmlEnum("Program")] FullScreen }

    public enum ProfileTriggerMode { Off, Resistance, Slope, Weapon, Bow, Vibration, Captured }

    /// <summary>Triggers that shake together with the usual rumble of the game.</summary>
    public enum TriggerShake { Off, Both, RightOnly, LeftOnly }

    /// <summary>Settings that tell about every change and can be copied.</summary>
    public abstract class HapticsModel
    {
        public event Action Changed;
        private bool copying;

        protected void Set<T>(ref T field, T value)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return;
            field = value;
            OnChanged();
        }

        protected void OnChanged()
        {
            if (!copying) Changed?.Invoke();
        }

        /// <summary>Tells about the change once, when everything is copied.</summary>
        public void CopyFrom(HapticsModel source)
        {
            copying = true;
            foreach (PropertyInfo property in GetType().GetProperties().Where(p => p.CanWrite && p.GetCustomAttribute<XmlIgnoreAttribute>() is null))
            {
                object value = property.GetValue(source);
                if (property.GetValue(this) is HapticsModel inner) inner.CopyFrom((HapticsModel)value);
                else property.SetValue(this, value);
            }
            copying = false;
            OnChanged();
        }
    }

    /// <summary>Trigger effect of the profile, set by zones as in ZerkSense5.</summary>
    public sealed class ProfileTrigger : HapticsModel
    {
        /// <summary>Trigger Lab of hbashton/DS4Windows in zones. The last number is the end of a weapon or the frequency of a vibration.</summary>
        public static readonly (string Id, ProfileTriggerMode Mode, int Start, int Strength, int Extra)[] Presets =
        [
            ("BalancedWeapon", ProfileTriggerMode.Weapon, 2, 7, 6),
            ("SoftResistance", ProfileTriggerMode.Resistance, 1, 3, 0),
            ("FirmResistance", ProfileTriggerMode.Resistance, 1, 6, 0),
            ("HairTrigger", ProfileTriggerMode.Weapon, 2, 6, 3),
            ("FullClick", ProfileTriggerMode.Weapon, 7, 8, 8), // the old effect of DS4Windows
            ("PistolBreak", ProfileTriggerMode.Weapon, 2, 8, 6),
            ("RifleBreak", ProfileTriggerMode.Weapon, 4, 8, 8),
            ("MachineGun", ProfileTriggerMode.Vibration, 2, 7, 22),
            ("RoadTexture", ProfileTriggerMode.Vibration, 1, 4, 10),
        ];

        private bool enabled;
        private ProfileTriggerMode mode = ProfileTriggerMode.Resistance;
        private int start = 2, end = 6, strength = 5, endStrength = 8, frequency = 30;
        private byte[] captured;

        public bool Enabled { get => enabled; set => Set(ref enabled, value); }
        public ProfileTriggerMode Mode { get => mode; set => Set(ref mode, value); }
        /// <summary>Both of the above as one choice. Off keeps the mode, and the effect of the game is not replaced.</summary>
        [XmlIgnore]
        public ProfileTriggerMode Effect
        {
            get => enabled ? mode : ProfileTriggerMode.Off;
            set
            {
                if (value == Effect) return;
                enabled = value != ProfileTriggerMode.Off;
                if (enabled) mode = value;
                if (HasEnd)
                {
                    start = Math.Clamp(start, StartRange.Min, StartRange.Max);
                    end = Math.Clamp(end, start + 1, EndRange.Max);
                }
                OnChanged();
            }
        }
        /// <summary>The end follows the start, so that it is always further.</summary>
        public int Start
        {
            get => start;
            set
            {
                value = Math.Clamp(value, StartRange.Min, StartRange.Max);
                if (value == start) return;
                start = value;
                if (HasEnd) end = Math.Max(end, start + 1);
                OnChanged();
            }
        }
        public int End
        {
            get => end;
            set
            {
                value = Math.Clamp(value, EndRange.Min, EndRange.Max);
                if (value == end) return;
                end = value;
                if (HasEnd) start = Math.Min(start, end - 1);
                OnChanged();
            }
        }

        private bool HasEnd => mode is ProfileTriggerMode.Slope or ProfileTriggerMode.Weapon or ProfileTriggerMode.Bow;
        /// <summary>Zones the controller accepts, see TriggerEffectGenerator by Nielk1.</summary>
        public (int Min, int Max) StartRange => mode switch
        {
            ProfileTriggerMode.Weapon => (2, 7),
            ProfileTriggerMode.Bow => (0, 7),
            ProfileTriggerMode.Slope => (0, 8),
            _ => (0, 9),
        };
        public (int Min, int Max) EndRange => mode switch
        {
            ProfileTriggerMode.Weapon => (3, 8),
            ProfileTriggerMode.Bow => (1, 8),
            _ => (1, 9),
        };
        public int Strength { get => strength; set => Set(ref strength, Math.Clamp(value, 1, 8)); }
        /// <summary>Strength at the end of a slope, snap of a bow.</summary>
        public int EndStrength { get => endStrength; set => Set(ref endStrength, Math.Clamp(value, 1, 8)); }
        public int Frequency { get => frequency; set => Set(ref frequency, Math.Clamp(value, 1, 255)); }
        /// <summary>Effect taken from a game.</summary>
        public byte[] Captured { get => captured; set => Set(ref captured, value is { Length: TriggerBlock.Size } ? value : null); }

        /// <summary>Number of the matching preset from 1, 0 for own values. Setting 0 turns the effect off.</summary>
        [XmlIgnore]
        public int Preset
        {
            get => 1 + Array.FindIndex(Presets, p => p.Mode == Effect && p.Start == start && p.Strength == strength
                && (p.Mode == ProfileTriggerMode.Resistance || p.Extra == (p.Mode == ProfileTriggerMode.Weapon ? end : frequency)));
            set
            {
                if (value <= 0 || value > Presets.Length)
                {
                    Effect = ProfileTriggerMode.Off;
                    return;
                }
                (_, mode, start, strength, int extra) = Presets[value - 1];
                enabled = true;
                if (mode == ProfileTriggerMode.Weapon) end = extra;
                else if (mode == ProfileTriggerMode.Vibration) frequency = extra;
                OnChanged();
            }
        }

        public byte[] Encode() => mode switch
        {
            ProfileTriggerMode.Resistance => TriggerBlock.Resistance(TriggerBlock.Flat(start, strength)),
            ProfileTriggerMode.Slope => TriggerBlock.Resistance(Slope()),
            ProfileTriggerMode.Weapon => TriggerBlock.Weapon(start, end, strength),
            ProfileTriggerMode.Bow => TriggerBlock.Bow(start, end, strength, endStrength),
            ProfileTriggerMode.Vibration => TriggerBlock.Vibration(start, strength, frequency),
            ProfileTriggerMode.Captured when captured is not null => captured,
            _ => TriggerBlock.Off(),
        };

        private int[] Slope()
        {
            int from = Math.Min(start, 8), to = Math.Clamp(end, from + 1, 9);
            return Enumerable.Range(0, TriggerBlock.ZoneCount).Select(i => i < from ? 0 : i >= to ? endStrength
                : (int)Math.Round(strength + (endStrength - strength) * (i - from) / (double)(to - from))).ToArray();
        }
    }

    /// <summary>Adaptive triggers and detailed vibration of one profile.</summary>
    public sealed class HapticsSettings : HapticsModel
    {
        private bool useSound;
        private SoundStyle soundStyle;
        private bool gameTriggers = true, gameHaptics = true, smoothRumble;
        private TriggerPriority priority;
        private TriggerShake triggerShake;
        private int gameGain = 100, soundGain = 100, soundCutoff = 120, soundPunch = 100, soundSmoothness = 80, soundGate = 5, smoothRumbleStrength = 100;
        private SoundMix soundMix;
        private SoundSource soundSource;

        public HapticsSettings()
        {
            foreach (HapticsModel side in new[] { LeftTrigger, RightTrigger }) side.Changed += OnChanged;
        }

        // ---- Triggers ----
        /// <summary>Full click of old profiles becomes a preset. The other two old effects had no strength and are gone.</summary>
        public void TakeOldEffects(InputDevices.TriggerEffects left, InputDevices.TriggerEffects right)
        {
            foreach (var (trigger, old) in new[] { (LeftTrigger, left), (RightTrigger, right) })
                if (old == InputDevices.TriggerEffects.FullClick && trigger.Effect == ProfileTriggerMode.Off)
                    trigger.Preset = 1 + Array.FindIndex(ProfileTrigger.Presets, p => p.Id == "FullClick");
        }

        /// <summary>Pass effects of the game on. Only a virtual DualSense receives them.</summary>
        public bool GameTriggers { get => gameTriggers; set => Set(ref gameTriggers, value); }
        public TriggerPriority Priority { get => priority; set => Set(ref priority, value); }
        public ProfileTrigger LeftTrigger { get; set; } = new ProfileTrigger();
        public ProfileTrigger RightTrigger { get; set; } = new ProfileTrigger();
        /// <summary>The way of ZerkSense5.</summary>
        public TriggerShake TriggerShake { get => triggerShake; set => Set(ref triggerShake, value); }

        public bool Shakes(int side) => triggerShake == TriggerShake.Both || triggerShake == (side == 0 ? TriggerShake.LeftOnly : TriggerShake.RightOnly);

        // ---- Vibration the game sends as sound ----
        public bool GameHaptics { get => gameHaptics; set => Set(ref gameHaptics, value); }
        public int GameGain { get => gameGain; set => Set(ref gameGain, Math.Clamp(value, 0, 200)); }

        // ---- Usual rumble played by the voice coils of the DualSense (ZerkSense5) ----
        public bool SmoothRumble { get => smoothRumble; set => Set(ref smoothRumble, value); }
        public int SmoothRumbleStrength { get => smoothRumbleStrength; set => Set(ref smoothRumbleStrength, Math.Clamp(value, 0, 200)); }

        // ---- Vibration made of the game sound ----
        public bool UseSound { get => useSound; set => Set(ref useSound, value); }
        public SoundStyle SoundStyle { get => soundStyle; set => Set(ref soundStyle, value); }
        public SoundMix SoundMix { get => soundMix; set => Set(ref soundMix, value); }
        public SoundSource SoundSource { get => soundSource; set => Set(ref soundSource, value); }

        public int SoundGain { get => soundGain; set => Set(ref soundGain, Math.Clamp(value, 0, 200)); }
        /// <summary>Sound above this frequency is not used. All the sound has its own limits.</summary>
        public int SoundCutoff { get => soundCutoff; set => Set(ref soundCutoff, Math.Clamp(value, 30, 400)); }
        /// <summary>How much louder the hits of the bass are.</summary>
        public int SoundPunch { get => soundPunch; set => Set(ref soundPunch, Math.Clamp(value, 0, 200)); }
        public int SoundSmoothness { get => soundSmoothness; set => Set(ref soundSmoothness, Math.Clamp(value, 20, 400)); }
        public int SoundGate { get => soundGate; set => Set(ref soundGate, Math.Clamp(value, 0, 30)); }

        /// <summary>Settings of profiles saved while there were two versions of this vibration, each with its own.</summary>
        [XmlAnyElement]
        public XmlElement[] OldSettings
        {
            get => null;
            set
            {
                if (value is null) return;
                var old = value.GroupBy(e => e.Name).ToDictionary(g => g.Key, g => g.First().InnerText);
                string Text(string name) => old.GetValueOrDefault(name, "");
                int Number(string name, int missing) => int.TryParse(Text(name), out int number) ? number : missing;
                if (!old.ContainsKey("SoundVersion")) return;

                UseSound = Text("SoundVersion") != "Off";
                SoundGate = Number("ZerkGate", soundGate);
                SoundSmoothness = Number("ZerkSmoothness", soundSmoothness);
                if (Text("SoundVersion") != "Fork")
                {
                    SoundStyle = Text("ZerkFullRange") == "true" ? SoundStyle.Full : Text("ZerkHitsOnly") == "true" ? SoundStyle.Hits : SoundStyle.Tone;
                    SoundGain = Number("ZerkIntensity", 100);
                    SoundCutoff = Number("ZerkCutoff", 120);
                    return;
                }
                bool subtle = Text("ForkResponse") == "Subtle";
                SoundStyle = SoundStyle.Bass;
                SoundGain = (int)Math.Round(Number("ForkGain", 100) * (subtle ? 0.68 : 1));
                SoundPunch = subtle ? 0 : Text("ForkResponse") == "Strong" ? 200 : 100;
                SoundCutoff = Text("ForkFocus") switch { "Deep" => 80, "Punchy" => 240, "Wide" => 400, _ => 160 };
                // This gate was fixed in that version.
                SoundGate = 5;
            }
        }

        public void Reset() => CopyFrom(new HapticsSettings());
    }
}
