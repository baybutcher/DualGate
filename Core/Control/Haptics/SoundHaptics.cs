using System;

namespace DS4Windows
{
    /// <summary>Turns sound (stereo, 48 kHz) into vibration (stereo, 3 kHz).</summary>
    internal abstract class SoundHaptics
    {
        public const int InputRate = 48000;
        private const int Step = InputRate / HapticsRing.Rate;

        protected readonly HapticsSettings settings;
        private int skipped;

        protected SoundHaptics(HapticsSettings settings) => this.settings = settings;

        public static SoundHaptics Create(HapticsSettings settings) => !settings.UseSound ? null
            : settings.SoundStyle == SoundStyle.Bass ? new BassHaptics(settings) : new ShapedHaptics(settings);

        /// <summary>False if the settings need another one.</summary>
        public static bool Fits(SoundHaptics current, HapticsSettings settings) => current switch
        {
            null => !settings.UseSound,
            BassHaptics => settings.UseSound && settings.SoundStyle == SoundStyle.Bass,
            _ => settings.UseSound && settings.SoundStyle != SoundStyle.Bass,
        };

        public void Feed(ReadOnlySpan<float> frames, HapticsRing output)
        {
            Prepare();
            for (int i = 0; i + 1 < frames.Length; i += 2)
            {
                Listen(frames[i], frames[i + 1]);
                if (++skipped < Step) continue;
                skipped = 0;
                var (left, right) = Sample();
                output.Write(left, right);
            }
        }

        protected abstract void Prepare();
        protected abstract void Listen(float left, float right);
        protected abstract (float Left, float Right) Sample();
    }

    /// <summary>Port of AudioHapticsProcessor, hbashton/DS4Windows (GPL-3): low frequencies as they are, louder on hits.</summary>
    internal sealed class BassHaptics : SoundHaptics
    {
        private const float GateStep = 0.0006f, GateOpenRate = 0.035f, GateCloseRate = 0.004f, RampStep = 0.004f;
        private const float AttackRate = 0.40f, ReleaseRate = 0.025f, UsualPunch = 1.5f;
        // The four choices of the fork. It balances their loudness by ear, between them the gain is interpolated.
        private static readonly (int Hz, float Gain)[] Loudness = [(80, 1.35f), (160, 1.0f), (240, 1.12f), (400, 0.92f)];

        private float filterRate, threshold, punch, gain;
        private int cutoff;
        private float filterLeft, filterRight, envelopeLeft, envelopeRight, gate, ramp;

        public BassHaptics(HapticsSettings settings) : base(settings) { }

        protected override void Prepare()
        {
            punch = settings.SoundPunch / 100.0f * UsualPunch;
            threshold = settings.SoundGate * GateStep;
            gain = settings.SoundGain / 100.0f * GainAt(settings.SoundCutoff);
            if (cutoff == settings.SoundCutoff) return;
            cutoff = settings.SoundCutoff;
            filterRate = 1 - MathF.Exp(-2 * MathF.PI * cutoff / InputRate);
        }

        private static float GainAt(int hz)
        {
            int next = Array.FindIndex(Loudness, p => hz <= p.Hz);
            if (next <= 0) return Loudness[next < 0 ? ^1 : 0].Gain;
            var (from, to) = (Loudness[next - 1], Loudness[next]);
            return from.Gain + (to.Gain - from.Gain) * (hz - from.Hz) / (to.Hz - from.Hz);
        }

        protected override void Listen(float left, float right)
        {
            filterLeft += (Math.Clamp(left, -1, 1) - filterLeft) * filterRate;
            filterRight += (Math.Clamp(right, -1, 1) - filterRight) * filterRate;
            Follow(ref envelopeLeft, filterLeft);
            Follow(ref envelopeRight, filterRight);
            float target = Math.Max(envelopeLeft, envelopeRight) > threshold ? 1 : 0;
            gate += (target - gate) * (target > gate ? GateOpenRate : GateCloseRate);
            ramp = Math.Min(1, ramp + RampStep);
        }

        protected override (float, float) Sample()
        {
            float level = gain * gate * ramp;
            return (SoftClip(filterLeft * level * (1 + punch * Math.Clamp(envelopeLeft, 0, 1))),
                SoftClip(filterRight * level * (1 + punch * Math.Clamp(envelopeRight, 0, 1))));
        }

        private void Follow(ref float envelope, float value)
        {
            float target = Math.Abs(value);
            envelope += (target - envelope) * (target > envelope ? AttackRate : ReleaseRate);
        }

        public static float SoftClip(float value)
        {
            float x = Math.Clamp(value, -4, 4), square = x * x;
            return Math.Clamp(x * (27 + square) / (27 + 9 * square), -1, 1);
        }
    }

    /// <summary>Port of AudioHaptics, ZerkSense5 (MIT): loudness of the bass drives a 90 Hz tone, or the sound itself is played.</summary>
    internal sealed class ShapedHaptics : SoundHaptics
    {
        private const double CarrierHz = 90, AttackMs = 3, HitReleaseMs = 30, HitAverageMs = 300, FullRangeReleaseMs = 60;
        private const double HitMargin = 1.15, HitBoost = 2.5, ShapedGain = 6, FullRangeGain = 2;
        private const double FullRangeLow = 30, FullRangeHigh = 1300;

        private sealed class Side
        {
            public readonly Biquad[] Bass = [new(), new()];
            public readonly Biquad[] Full = [new(), new(), new(), new(), new()];
            public double Value, Envelope, Fast, Slow;

            public Side()
            {
                Full[0].HighPass(FullRangeLow);
                for (int i = 1; i < Full.Length; i++) Full[i].LowPass(FullRangeHigh);
            }
        }

        private static readonly double Attack = Rate(AttackMs), HitRelease = Rate(HitReleaseMs), HitAverage = Rate(HitAverageMs), FullRangeRelease = Rate(FullRangeReleaseMs);

        private readonly Side left = new(), right = new();
        private double release, gate, gain, carrier;
        private bool hitsOnly, fullRange;
        private int cutoff;

        public ShapedHaptics(HapticsSettings settings) : base(settings) { }

        protected override void Prepare()
        {
            release = Rate(settings.SoundSmoothness);
            gate = settings.SoundGate / 100.0 * 0.1;
            (hitsOnly, fullRange) = (settings.SoundStyle == SoundStyle.Hits, settings.SoundStyle == SoundStyle.Full);
            gain = settings.SoundGain / 100.0 * (fullRange ? FullRangeGain : ShapedGain);
            if (cutoff == settings.SoundCutoff) return;
            cutoff = settings.SoundCutoff;
            foreach (Side side in new[] { left, right })
                foreach (Biquad filter in side.Bass) filter.LowPass(cutoff);
        }

        protected override void Listen(float l, float r)
        {
            Listen(left, l);
            Listen(right, r);
        }

        private void Listen(Side side, double value)
        {
            foreach (Biquad filter in fullRange ? side.Full : side.Bass) value = filter.Run(value);
            side.Value = value;
            double level = Math.Abs(value);
            if (hitsOnly && !fullRange)
            {
                Follow(ref side.Fast, level, HitRelease);
                side.Slow += (side.Fast - side.Slow) * HitAverage;
                level = Math.Max(0, side.Fast - side.Slow * HitMargin) * HitBoost;
            }
            Follow(ref side.Envelope, level, fullRange ? FullRangeRelease : release);
        }

        protected override (float, float) Sample()
        {
            if (fullRange) return (Direct(left), Direct(right));
            double tone = Math.Sin(carrier);
            carrier = (carrier + 2 * Math.PI * CarrierHz / HapticsRing.Rate) % (2 * Math.PI);
            return (Shaped(left, tone), Shaped(right, tone));
        }

        private float Direct(Side side)
        {
            double open = gate <= 0 ? 1 : Math.Clamp((side.Envelope - gate) / gate, 0, 1);
            return (float)Math.Tanh(side.Value * gain * open);
        }

        private float Shaped(Side side, double tone) => (float)(Math.Min(1, Math.Max(0, side.Envelope - gate) * gain) * tone);

        private static void Follow(ref double envelope, double value, double release) =>
            envelope += (value - envelope) * (value > envelope ? Attack : release);

        private static double Rate(double ms) => 1 - Math.Exp(-1000.0 / (ms * InputRate));

        private sealed class Biquad
        {
            private double b0, b1, b2, a1, a2, z1, z2;

            public void LowPass(double hz) => Set(hz, cos => ((1 - cos) / 2, 1 - cos));
            public void HighPass(double hz) => Set(hz, cos => ((1 + cos) / 2, -(1 + cos)));

            private void Set(double hz, Func<double, (double Edge, double Middle)> shape)
            {
                double angle = 2 * Math.PI * hz / InputRate, cos = Math.Cos(angle), alpha = Math.Sin(angle) / (2 * Math.Sqrt(0.5)), scale = 1 + alpha;
                var (edge, middle) = shape(cos);
                b0 = b2 = edge / scale;
                b1 = middle / scale;
                a1 = -2 * cos / scale;
                a2 = (1 - alpha) / scale;
            }

            public double Run(double x)
            {
                double y = b0 * x + z1;
                z1 = b1 * x - a1 * y + z2;
                z2 = b2 * x - a2 * y;
                return y;
            }
        }
    }
}
