using System;
using System.Runtime.InteropServices;
using System.Threading;
using static DS4Windows.CoreAudio;

namespace DS4Windows
{
    /// <summary>
    /// Listens to what one program (with its child processes) plays, or to everything except one.
    /// Does not depend on the chosen sound device and its volume. Based on LoopbackCapture of ZerkSense5 (MIT). Windows 10 2004 or newer.
    /// </summary>
    internal sealed class SoundCapture : IDisposable
    {
        public delegate void Handler(ReadOnlySpan<float> frames);

        private const long Buffer = 200_000; // 20 ms
        private readonly int process;
        private readonly bool except;
        private readonly Handler handler;
        private readonly ManualResetEvent stop = new(false);
        private readonly Thread thread;

        /// <summary>Why it does not work, null while everything is fine.</summary>
        public string Error { get; private set; }

        /// <param name="except">Listen to everything but this process.</param>
        public SoundCapture(int process, bool except, Handler handler)
        {
            (this.process, this.except, this.handler) = (process, except, handler);
            thread = new Thread(Run) { IsBackground = true, Name = "Sound capture", Priority = ThreadPriority.AboveNormal };
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }

        private void Run()
        {
            do
            {
                try
                {
                    Listen();
                    Error = null;
                }
                catch (Exception ex) when (ex is COMException or InvalidCastException or TimeoutException or EntryPointNotFoundException)
                {
                    if (Error is null) AppLogger.LogToGui($"Sound capture: {ex.Message} (0x{ex.HResult:X8})", true);
                    Error = ex.Message;
                }
            }
            while (!stop.WaitOne(2000));
        }

        private unsafe void Listen()
        {
            IAudioClient client = Activate();
            try
            {
                var format = new WaveFormat { Tag = 3, Channels = 2, Rate = SoundHaptics.InputRate, Bits = 32, BlockSize = 8, BytesPerSecond = SoundHaptics.InputRate * 8 };
                Check(client.Initialize(0, Loopback | EventCallback | ConvertFormat | GoodConversion, Buffer, 0, (IntPtr)(&format), IntPtr.Zero), "Initialize");
                using var ready = new AutoResetEvent(false);
                Check(client.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle()), "SetEventHandle");
                var capture = Service<IAudioCaptureClient>(client);
                Check(client.Start(), "Start");
                using var volume = new OutputVolume(process, except);
                WaitHandle[] events = [stop, ready];
                while (WaitHandle.WaitAny(events, 500) != 0)
                {
                    while (true)
                    {
                        Check(capture.GetNextPacketSize(out uint size), "GetNextPacketSize");
                        if (size == 0) break;
                        Check(capture.GetBuffer(out IntPtr data, out uint frames, out uint flags, out _, out _), "GetBuffer");
                        if ((flags & SilentBuffer) == 0 && frames > 0) handler(volume.Restore(new ReadOnlySpan<float>((void*)data, (int)frames * 2)));
                        capture.ReleaseBuffer(frames);
                    }
                }
                client.Stop();
            }
            finally
            {
                Marshal.ReleaseComObject(client);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ActivationParameters
        {
            public int Type, Process, Mode;
        }

        private unsafe IAudioClient Activate()
        {
            const int processLoopback = 1;
            const ushort blobType = 65;
            var parameters = new ActivationParameters { Type = processLoopback, Process = process, Mode = except ? 1 : 0 };
            var variant = stackalloc byte[24];
            new Span<byte>(variant, 24).Clear();
            *(ushort*)variant = blobType;
            *(int*)(variant + 8) = sizeof(ActivationParameters);
            *(void**)(variant + 16) = &parameters;

            using var handler = new Completion();
            Guid id = typeof(IAudioClient).GUID;
            Check(ActivateAudioInterfaceAsync(@"VAD\Process_Loopback", ref id, (IntPtr)variant, handler, out var operation), "ActivateAudioInterfaceAsync");
            if (!handler.Done.WaitOne(5000)) throw new TimeoutException("Sound capture did not start");
            operation.GetActivateResult(out int result, out object client);
            Check(result, "Process loopback");
            return (IAudioClient)client;
        }

        [ClassInterface(ClassInterfaceType.None)]
        private sealed class Completion : IActivateAudioInterfaceCompletionHandler, IAgileObject, IDisposable
        {
            public readonly ManualResetEvent Done = new(false);
            public void ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation) => Done.Set();
            public void Dispose() => Done.Dispose();
        }

        public void Dispose()
        {
            stop.Set();
            thread.Join(1000);
        }
    }
}
