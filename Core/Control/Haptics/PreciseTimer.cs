using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace DS4Windows
{
    /// <summary>Waits with an accuracy of about half a millisecond without loading the processor. Usual waits are off by up to 15 ms.</summary>
    internal sealed class PreciseTimer : WaitHandle
    {
        private const uint HighResolution = 2, AllAccess = 0x1F0003;

        public PreciseTimer() => SafeWaitHandle = new SafeWaitHandle(CreateWaitableTimerExW(IntPtr.Zero, IntPtr.Zero, HighResolution, AllAccess), true);

        /// <summary>Waits for the moment (Stopwatch ticks).</summary>
        public void WaitUntil(long moment)
        {
            long due = -(long)((moment - Stopwatch.GetTimestamp()) * 1e7 / Stopwatch.Frequency);
            if (due < 0 && SetWaitableTimer(SafeWaitHandle, ref due, 0, IntPtr.Zero, IntPtr.Zero, false)) WaitOne();
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr CreateWaitableTimerExW(IntPtr security, IntPtr name, uint flags, uint access);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetWaitableTimer(SafeWaitHandle timer, ref long due, int period, IntPtr routine, IntPtr argument, bool resume);
    }
}
