using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Rect = Windows.Foundation.Rect;

namespace DS4Windows
{
    /// <summary>A screen of the Windows desktop. Bounds are in pixels.</summary>
    public sealed class DisplayScreen
    {
        /// <summary>Name of the screen, like \\.\DISPLAY1.</summary>
        public string DeviceName { get; private init; }
        public Rect Bounds { get; private init; }
        public bool Primary { get; private init; }

        /// <summary>The whole desktop: all screens together.</summary>
        public static Rect Desktop => new Rect(GetSystemMetrics(SM_XVIRTUALSCREEN), GetSystemMetrics(SM_YVIRTUALSCREEN),
            GetSystemMetrics(SM_CXVIRTUALSCREEN), GetSystemMetrics(SM_CYVIRTUALSCREEN));

        public static List<DisplayScreen> All()
        {
            List<DisplayScreen> result = new List<DisplayScreen>();
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr monitor, IntPtr dc, IntPtr area, IntPtr data) =>
            {
                MonitorInfo info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
                if (GetMonitorInfoW(monitor, ref info))
                {
                    result.Add(new DisplayScreen
                    {
                        DeviceName = info.DeviceName,
                        Bounds = new Rect(info.Left, info.Top, info.Right - info.Left, info.Bottom - info.Top),
                        Primary = (info.Flags & MONITORINFOF_PRIMARY) != 0,
                    });
                }

                return true;
            }, IntPtr.Zero);
            return result;
        }

        private const int SM_XVIRTUALSCREEN = 76, SM_YVIRTUALSCREEN = 77, SM_CXVIRTUALSCREEN = 78, SM_CYVIRTUALSCREEN = 79;
        private const uint MONITORINFOF_PRIMARY = 1;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct MonitorInfo
        {
            public int Size;
            public int Left, Top, Right, Bottom;
            public int WorkLeft, WorkTop, WorkRight, WorkBottom;
            public uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string DeviceName;
        }

        private delegate bool MonitorCallback(IntPtr monitor, IntPtr dc, IntPtr area, IntPtr data);

        [DllImport("user32.dll")]
        private static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorCallback callback, IntPtr data);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfo info);

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int index);
    }
}
