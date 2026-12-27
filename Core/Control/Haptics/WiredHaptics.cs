using System;
using System.Runtime.InteropServices;
using System.Threading;
using static DS4Windows.CoreAudio;

namespace DS4Windows
{
    /// <summary>
    /// Vibration of a DualSense on a cable: channels 3 and 4 of its own sound card.
    /// Based on WiredAudio of ZerkSense5 (MIT).
    /// </summary>
    internal sealed class WiredHaptics : IDisposable
    {
        private const long Buffer = 200_000; // 20 ms
        private readonly Guid container;
        private readonly HapticsRing ring = new(HapticsRing.Rate * 30 / 1000, HapticsRing.Rate * 80 / 1000);
        private readonly ManualResetEvent stop = new(false);
        private readonly Thread thread;

        /// <summary>The sound card is found and takes vibration.</summary>
        public bool Works { get; private set; }

        private WiredHaptics(Guid container)
        {
            this.container = container;
            thread = new Thread(Run) { IsBackground = true, Name = "DualSense USB haptics", Priority = ThreadPriority.AboveNormal };
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }

        /// <summary>null if Windows does not know which devices belong to this controller.</summary>
        public static WiredHaptics Open(string devicePath) => ContainerOf(devicePath) is Guid id ? new WiredHaptics(id) : null;

        public void Write(ReadOnlySpan<float> left, ReadOnlySpan<float> right)
        {
            for (int i = 0; i < left.Length; i++) ring.Write(left[i], right[i]);
        }

        private void Run()
        {
            do
            {
                try
                {
                    Play();
                }
                catch (Exception ex) when (ex is COMException or InvalidCastException)
                {
                    AppLogger.LogToGui($"DualSense haptics over USB: {ex.Message} (0x{ex.HResult:X8})", true);
                }
                Works = false;
            }
            while (!stop.WaitOne(3000));
        }

        private unsafe void Play()
        {
            IMMDevice device = Find();
            if (device is null) return;
            IAudioClient client = null;
            IntPtr mix = IntPtr.Zero;
            try
            {
                client = CoreAudio.Open(device);
                Check(client.GetMixFormat(out mix), "GetMixFormat");
                int channels = Marshal.PtrToStructure<WaveFormat>(mix).Channels;
                if (channels < 4) return;
                // Our own format, Windows converts it: the mix format can be anything.
                var format = stackalloc byte[40];
                *(WaveFormat*)format = new WaveFormat
                {
                    Tag = 0xFFFE, Channels = 4, Rate = SoundHaptics.InputRate, Bits = 32, BlockSize = 16, BytesPerSecond = SoundHaptics.InputRate * 16, ExtraSize = 22,
                };
                *(ushort*)(format + 18) = 32;
                *(uint*)(format + 20) = 0x33; // quadraphonic, as in the descriptor of the controller
                *(Guid*)(format + 24) = new Guid("00000003-0000-0010-8000-00aa00389b71");
                Check(client.Initialize(0, EventCallback | ConvertFormat | GoodConversion, Buffer, 0, (IntPtr)format, IntPtr.Zero), "Initialize");
                using var ready = new AutoResetEvent(false);
                Check(client.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle()), "SetEventHandle");
                Check(client.GetBufferSize(out uint size), "GetBufferSize");
                var render = Service<IAudioRenderClient>(client);
                Check(client.Start(), "Start");
                Works = true;
                const int step = SoundHaptics.InputRate / HapticsRing.Rate;
                float[] left = new float[1], right = new float[1];
                float fromLeft = 0, fromRight = 0;
                int phase = 0;
                WaitHandle[] events = [stop, ready];
                while (WaitHandle.WaitAny(events, 500) != 0)
                {
                    Check(client.GetCurrentPadding(out uint padding), "GetCurrentPadding");
                    uint frames = size - padding;
                    if (frames == 0) continue;
                    Check(render.GetBuffer(frames, out IntPtr data), "GetBuffer");
                    var output = (float*)data;
                    for (int i = 0; i < frames; i++, output += 4)
                    {
                        if (phase == 0)
                        {
                            (fromLeft, fromRight) = (left[0], right[0]);
                            left[0] = right[0] = 0;
                            ring.Mix(left, right, 1);
                        }
                        float part = (float)phase / step;
                        output[0] = output[1] = 0;
                        output[2] = Math.Clamp(fromLeft + (left[0] - fromLeft) * part, -1, 1);
                        output[3] = Math.Clamp(fromRight + (right[0] - fromRight) * part, -1, 1);
                        phase = (phase + 1) % step;
                    }
                    render.ReleaseBuffer(frames, 0);
                }
                client.Stop();
            }
            finally
            {
                if (mix != IntPtr.Zero) Marshal.FreeCoTaskMem(mix);
                if (client != null) Marshal.ReleaseComObject(client);
                Marshal.ReleaseComObject(device);
            }
        }

        private IMMDevice Find()
        {
            IMMDeviceEnumerator list = Devices();
            try
            {
                if (list.EnumAudioEndpoints(Render, Active, out var devices) != 0) return null;
                devices.GetCount(out uint count);
                for (uint i = 0; i < count; i++)
                {
                    if (devices.Item(i, out IMMDevice device) != 0) continue;
                    if (Read(device, Container) is Guid id && id == container) return device;
                    Marshal.ReleaseComObject(device);
                }
                return null;
            }
            finally
            {
                Marshal.ReleaseComObject(list);
            }
        }

        private static Guid? ContainerOf(string path)
        {
            // \\?\hid#vid_054c&pid_0ce6&mi_03#7&1#{interface} -> hid\vid_054c&pid_0ce6&mi_03\7&1
            int end = path.LastIndexOf('#');
            if (end < 4) return null;
            string id = path[4..end].Replace('#', '\\');
            if (CM_Locate_DevNodeW(out uint node, id, 0) != 0) return null;
            PropertyKey key = Container;
            var data = new byte[16];
            uint size = 16;
            return CM_Get_DevNode_PropertyW(node, ref key, out _, data, ref size, 0) == 0 && size == 16 ? new Guid(data) : null;
        }

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Locate_DevNodeW(out uint node, string id, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_DevNode_PropertyW(uint node, ref PropertyKey key, out uint type, byte[] data, ref uint size, uint flags);

        public void Dispose()
        {
            stop.Set();
            thread.Join(1000);
        }
    }
}
