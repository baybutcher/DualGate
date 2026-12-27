using System;

namespace DS4Windows
{
    /// <summary>Queue of vibration samples between the thread that gets the sound and the one that sends it to the controller.</summary>
    internal sealed class HapticsRing
    {
        public const int Rate = 3000;
        // Quiet for longer than this: the queue is left to run dry and nothing is sent.
        private const int SilenceSamples = Rate / 5;
        private const float Silence = 0.004f;

        private readonly float[] left = new float[Rate / 4], right = new float[Rate / 4];
        private readonly int start, limit;
        private int read, count, quiet = SilenceSamples;
        private bool playing;
        private float peakLeft, peakRight;

        /// <param name="start">How many samples to gather before playing.</param>
        /// <param name="limit">More than this is a growing delay: the oldest are dropped.</param>
        public HapticsRing(int start, int limit) => (this.start, this.limit) = (start, limit);

        public bool HasSound
        {
            get { lock (left) return playing || count >= start; }
        }

        public void Write(float l, float r)
        {
            lock (left)
            {
                float a = Math.Abs(l), b = Math.Abs(r);
                (peakLeft, peakRight) = (Math.Max(peakLeft, a), Math.Max(peakRight, b));
                quiet = a > Silence || b > Silence ? 0 : quiet + 1;
                if (quiet > SilenceSamples) return;
                int write = (read + count) % left.Length;
                (left[write], right[write]) = (l, r);
                count++;
                if (count > limit)
                {
                    read = (read + count - start) % left.Length;
                    count = start;
                }
            }
        }

        /// <summary>Adds the next samples to the given ones.</summary>
        public void Mix(Span<float> l, Span<float> r, float gain)
        {
            lock (left)
            {
                if (!playing && count < start) return;
                playing = true;
                for (int i = 0; i < l.Length; i++)
                {
                    if (count == 0)
                    {
                        playing = false;
                        return;
                    }
                    l[i] += left[read] * gain;
                    r[i] += right[read] * gain;
                    read = (read + 1) % left.Length;
                    count--;
                }
            }
        }

        /// <summary>The loudest since the last call, for showing on screen.</summary>
        public (float Left, float Right) TakePeak()
        {
            lock (left)
            {
                var peak = (peakLeft, peakRight);
                peakLeft = peakRight = 0;
                return peak;
            }
        }

        public void Clear()
        {
            lock (left)
            {
                count = 0;
                playing = false;
                quiet = SilenceSamples;
            }
        }
    }
}
