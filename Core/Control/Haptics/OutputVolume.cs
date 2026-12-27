using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using static DS4Windows.CoreAudio;

namespace DS4Windows
{
    /// <summary>
    /// Makes vibration from sound independent of the Windows volume. The captured sound is lowered by the slider of the
    /// program in the mixer and, on some sound cards, by the volume of the card as well. Windows does not tell which cards.
    /// The level meters show the sound before that, so the captured sound is compared with them.
    /// </summary>
    internal sealed class OutputVolume : IDisposable
    {
        private const int StepFrames = SoundHaptics.InputRate / 100, WindowSteps = 30, SearchSteps = 100;
        private const float Silence = 0.0005f, Tolerance = 0.3f, MaximumGain = 100;

        private readonly int process;
        private readonly bool wholeSound;
        private IAudioEndpointVolume card;
        private ISimpleAudioVolume slider;
        private IAudioMeterInformation meter;
        private string source;
        private float[] louder = [];

        private int frames, steps, sinceSearch = SearchSteps;
        private float peak, heard, played, gain = 1;
        private float cardLevel = 1, sliderLevel = 1;
        // Found out by comparing.
        private bool cardLowers;

        /// <param name="wholeSound">Everything but the process is captured. The mixer is not known then, only the volume of the card.</param>
        public OutputVolume(int process, bool wholeSound) => (this.process, this.wholeSound) = (process, wholeSound);

        /// <summary>The same sound as if everything were at 100%.</summary>
        public ReadOnlySpan<float> Restore(ReadOnlySpan<float> sound)
        {
            foreach (float value in sound) peak = Math.Max(peak, Math.Abs(value));
            frames += sound.Length / 2;
            if (frames >= StepFrames)
            {
                Watch();
                (frames, peak) = (0, 0);
            }
            if (gain == 1) return sound;
            if (louder.Length < sound.Length) louder = new float[sound.Length];
            for (int i = 0; i < sound.Length; i++) louder[i] = sound[i] * gain;
            return louder.AsSpan(0, sound.Length);
        }

        private void Watch()
        {
            if (++sinceSearch >= SearchSteps)
            {
                sinceSearch = 0;
                Search();
            }
            if (meter is null) return;
            float now = 0, decibels = 0, part = 1;
            if (card.GetMasterVolumeLevel(out decibels) != 0 || meter.GetPeakValue(out now) != 0 || slider is not null && slider.GetMasterVolume(out part) != 0)
            {
                Forget();
                return;
            }
            (cardLevel, sliderLevel) = (MathF.Pow(10, decibels / 20), part);
            heard += peak;
            played += now;
            if (++steps >= WindowSteps)
            {
                if (heard > 0 && played > Silence * steps) Learn(heard / played);
                (heard, played, steps) = (0, 0, 0);
            }
            float lowered = Lowered(cardLowers);
            gain = lowered > 0.98f ? 1 : Math.Min(MaximumGain, 1 / Math.Max(lowered, 0.0001f));
        }

        private float Lowered(bool byCard) => (byCard ? cardLevel : 1) * sliderLevel;

        private void Learn(float ratio)
        {
            float Miss(bool byCard) => Math.Abs(MathF.Log(ratio / Math.Max(Lowered(byCard), 0.0001f)));
            float miss = Miss(cardLowers), other = Miss(!cardLowers);
            // The answer changes only if the other one is clearly better: at 100% they are the same. If both are far off,
            // the sound is quieter for a reason that is not known here.
            if (other < miss - 0.05f && other <= Tolerance) cardLowers = !cardLowers;
        }

        // ---- Where the sound is played ----

        private void Search()
        {
            IMMDeviceEnumerator devices = Devices();
            try
            {
                string main = null;
                if (devices.GetDefaultAudioEndpoint(Render, 0, out IMMDevice device) == 0)
                {
                    device.GetId(out main);
                    if (Take(device, main)) return;
                }
                // A program may play through another card.
                if (!wholeSound && devices.EnumAudioEndpoints(Render, Active, out var all) == 0)
                {
                    all.GetCount(out uint count);
                    for (uint i = 0; i < count; i++)
                    {
                        if (all.Item(i, out device) != 0) continue;
                        device.GetId(out string id);
                        if (id != main && Take(device, id)) return;
                    }
                }
                // A silent program keeps what is known about it.
                if (wholeSound) Forget();
            }
            finally
            {
                Marshal.ReleaseComObject(devices);
            }
        }

        /// <returns>False if the program plays nothing here.</returns>
        private bool Take(IMMDevice device, string id)
        {
            try
            {
                if (wholeSound)
                {
                    if (id == source) return true;
                    Forget();
                    meter = Part<IAudioMeterInformation>(device);
                }
                else
                {
                    object session = SessionOf(device, out string name);
                    if (session is null) return false;
                    if (name == source)
                    {
                        Marshal.ReleaseComObject(session);
                        return true;
                    }
                    Forget();
                    (slider, meter) = ((ISimpleAudioVolume)session, (IAudioMeterInformation)session);
                    id = name;
                }
                card = Part<IAudioEndpointVolume>(device);
                source = id;
                return true;
            }
            finally
            {
                Marshal.ReleaseComObject(device);
            }
        }

        /// <summary>What the program plays now, or a program it has started: browsers play sound that way.</summary>
        private object SessionOf(IMMDevice device, out string name)
        {
            name = null;
            var manager = Part<IAudioSessionManager2>(device);
            IAudioSessionEnumerator sessions = null;
            object found = null;
            try
            {
                if (manager.GetSessionEnumerator(out sessions) != 0) return null;
                sessions.GetCount(out int count);
                bool exact = false;
                for (int i = 0; i < count && !exact; i++)
                {
                    if (sessions.GetSession(i, out object item) != 0) continue;
                    var session = (IAudioSessionControl2)item;
                    if (((IAudioMeterInformation)item).GetPeakValue(out float now) == 0 && now > Silence && session.GetProcessId(out int id) >= 0
                        && ((exact = id == process) || found is null && StartedByProcess(id)))
                    {
                        if (found is not null) Marshal.ReleaseComObject(found);
                        found = item;
                        session.GetSessionInstanceIdentifier(out name);
                    }
                    else Marshal.ReleaseComObject(item);
                }
                return found;
            }
            finally
            {
                if (sessions is not null) Marshal.ReleaseComObject(sessions);
                Marshal.ReleaseComObject(manager);
            }
        }

        private readonly Dictionary<int, bool> started = [];

        private bool StartedByProcess(int id)
        {
            if (started.TryGetValue(id, out bool known)) return known;
            int parent = id;
            for (int depth = 0; depth < 8 && parent > 4 && parent != process; depth++) parent = ParentOf(parent);
            return started[id] = parent == process;
        }

        private static int ParentOf(int id)
        {
            const int limitedInformation = 0x1000;
            IntPtr handle = OpenProcess(limitedInformation, false, id);
            if (handle == IntPtr.Zero) return 0;
            try
            {
                var information = new IntPtr[6];
                return NtQueryInformationProcess(handle, 0, information, IntPtr.Size * 6, out _) == 0 ? (int)information[5] : 0;
            }
            finally
            {
                CloseHandle(handle);
            }
        }

        [DllImport("kernel32.dll")]
        private static extern IntPtr OpenProcess(int access, bool inherit, int id);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("ntdll.dll")]
        private static extern int NtQueryInformationProcess(IntPtr process, int kind, [Out] IntPtr[] information, int size, out int written);

        private void Forget()
        {
            if (card is not null) Marshal.ReleaseComObject(card);
            // The slider and the meter of a program are one object.
            if (meter is not null) Marshal.ReleaseComObject(meter);
            (card, slider, meter, source) = (null, null, null, null);
            (cardLevel, sliderLevel, gain, cardLowers) = (1, 1, 1, false);
            (heard, played, steps) = (0, 0, 0);
        }

        public void Dispose() => Forget();
    }
}
