using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using DS4Windows.InputDevices;

namespace DS4Windows
{
    public enum DsxState { Off, Listening, PortBusy }

    /// <summary>
    /// Takes commands of game mods made for DSX: JSON over UDP, only from this computer. The mods set trigger effects and lights.
    /// Based on ZerkSense5 (MIT) and hbashton/DS4Windows (GPL-3).
    /// </summary>
    public sealed class DsxServer(ControlService hub) : IDisposable
    {
        public const int DefaultPort = 6969;
        private const int RetryMs = 3000;
        private const string PortFile = @"C:\Temp\DualSenseX\DualSenseX_PortNumber.txt"; // mods read the port from here

        private readonly object gate = new();
        private Session session;

        private sealed class Session
        {
            public readonly ManualResetEvent Stopping = new(false);
            public volatile UdpClient Socket;
            public volatile bool Stop;
        }

        public DsxState State { get; private set; }
        public event Action StateChanged;

        public void Start(int port)
        {
            lock (gate)
            {
                Stop();
                var started = session = new Session();
                new Thread(() => Run(started, port)) { IsBackground = true, Name = "DSX" }.Start();
            }
        }

        public void Stop()
        {
            lock (gate)
            {
                if (session is null) return;
                session.Stop = true;
                session.Stopping.Set();
                session.Socket?.Dispose();
                session = null;
                for (int slot = 0; slot < hub.Haptics.Length; slot++) Reset(slot);
            }
            Show(DsxState.Off);
        }

        public void Dispose() => Stop();

        private void Show(DsxState state)
        {
            if (State == state) return;
            State = state;
            StateChanged?.Invoke();
        }

        private void Show(Session own, DsxState state)
        {
            if (!own.Stop) Show(state);
        }

        private void Run(Session own, int port)
        {
            while (!own.Stop)
            {
                // The port may be taken by DSX or a fork. Once they are closed, it is ours without a restart.
                if (Open(own, port))
                {
                    AppLogger.LogToGui($"DSX: 127.0.0.1:{port}", false);
                    Show(own, DsxState.Listening);
                    Listen(own);
                }
                else Show(own, DsxState.PortBusy);
                own.Stopping.WaitOne(RetryMs);
            }
        }

        private static bool Open(Session own, int port)
        {
            var socket = new UdpClient(AddressFamily.InterNetwork) { ExclusiveAddressUse = true };
            try
            {
                socket.Client.Bind(new IPEndPoint(IPAddress.Loopback, port));
            }
            catch (SocketException)
            {
                socket.Dispose();
                return false;
            }
            own.Socket = socket;
            if (own.Stop) socket.Dispose();
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(PortFile));
                File.WriteAllText(PortFile, port.ToString());
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // most mods use 6969 anyway
            return true;
        }

        private void Listen(Session own)
        {
            var from = new IPEndPoint(IPAddress.Any, 0);
            while (!own.Stop)
            {
                try
                {
                    byte[] data = own.Socket.Receive(ref from);
                    lock (gate)
                    {
                        if (own.Stop) return;
                        Handle(data);
                    }
                    byte[] reply = JsonSerializer.SerializeToUtf8Bytes(Status());
                    own.Socket.Send(reply, reply.Length, from);
                }
                catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionReset) { } // the mod did not wait for the reply
                catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException && ex is not ObjectDisposedException) { } // not a DSX packet
                catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
                {
                    own.Socket.Dispose();
                    return;
                }
            }
        }

        private void Handle(byte[] data)
        {
            using var packet = JsonDocument.Parse(data);
            if (packet.RootElement.ValueKind != JsonValueKind.Object
                || !packet.RootElement.TryGetProperty("instructions", out var list) || list.ValueKind != JsonValueKind.Array) return;
            foreach (var item in list.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("type", out var type)
                    || !item.TryGetProperty("parameters", out var parameters) || parameters.ValueKind != JsonValueKind.Array) continue;
                int[] values = [.. parameters.EnumerateArray().Select(v => Number(v))];
                if (values.Length > 0 && values[0] >= 0 && values[0] < hub.Haptics.Length) Execute(Kind(type), values);
            }
        }

        private void Execute(int kind, int[] values)
        {
            int slot = values[0];
            HapticsPlayer player = hub.Haptics[slot];
            if (player is null) return;
            var dualSense = hub.DS4Controllers[slot] as DualSenseDevice;
            switch (kind)
            {
                case 1 when values.Length >= 3 && values[1] is 1 or 2:
                    if (DsxEffect.Encode(values[2], values[3..]) is { } effect) player.SetModTrigger(values[1] - 1, effect);
                    break;
                case 2 when values.Length >= 4:
                    int brightness = values.Length > 4 ? Math.Clamp(values[4], 0, 255) : 255;
                    byte Shade(int value) => (byte)(Math.Clamp(value, 0, 255) * brightness / 255);
                    DS4LightBar.ModColor[slot] = new DS4Color(Shade(values[1]), Shade(values[2]), Shade(values[3]));
                    break;
                case 3 when values.Length >= 6:
                    dualSense?.SetModLeds(player: (byte)Enumerable.Range(0, 5).Where(i => values[i + 1] != 0).Sum(i => 1 << i));
                    break;
                case 5 when values.Length >= 2:
                    dualSense?.SetModLeds(mic: values[1] switch { 0 => 1, 1 => 2, _ => 0 });
                    break;
                case 6 when values.Length >= 2:
                    dualSense?.SetModLeds(player: values[1] switch { 0 => 0x04, 1 => 0x0A, 2 => 0x15, 3 => 0x1B, 4 => 0x1F, _ => 0 });
                    break;
                case 7:
                    Reset(slot);
                    break;
            }
        }

        private void Reset(int slot)
        {
            hub.Haptics[slot]?.ResetMod();
            DS4LightBar.ModColor[slot] = null;
            (hub.DS4Controllers[slot] as DualSenseDevice)?.ResetModLeds();
        }

        private object Status()
        {
            var devices = new List<object>();
            int battery = 0;
            for (int slot = 0; slot < hub.Haptics.Length; slot++)
            {
                DS4Device device = hub.DS4Controllers[slot];
                if (device is null || hub.Haptics[slot] is null) continue;
                bool triggers = device is DualSenseDevice;
                if (devices.Count == 0) battery = device.getBattery();
                devices.Add(new
                {
                    Index = slot,
                    MacAddress = device.getMacAddress(),
                    DeviceType = !triggers ? 3 : device.HidDevice.Attributes.ProductId == 0x0DF2 ? 1 : 0, // DualShock 4 v2, Edge, DualSense
                    ConnectionType = device.getConnectionType() == ConnectionType.BT ? 1 : 0,
                    BatteryLevel = device.getBattery(),
                    IsSupportAT = triggers,
                    IsSupportLightBar = true,
                    IsSupportPlayerLED = triggers,
                    IsSupportLegacyPlayerLED = triggers,
                    IsSupportMicLED = triggers,
                });
            }
            return new
            {
                Status = "DSX Received UDP Instructions",
                TimeReceived = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                isControllerConnected = devices.Count > 0,
                BatteryLevel = battery,
                Devices = devices,
            };
        }

        private static int Kind(JsonElement type) => type.ValueKind != JsonValueKind.String ? Number(type) : type.GetString().ToLowerInvariant() switch
        {
            "triggerupdate" => 1,
            "rgbupdate" => 2,
            "playerled" => 3,
            "micled" => 5,
            "playerlednewrevision" => 6,
            "resettousersettings" => 7,
            _ => 0,
        };

        private static int Number(JsonElement value) => value.ValueKind switch
        {
            JsonValueKind.Number => value.TryGetInt32(out int number) ? number : (int)Math.Clamp(value.GetDouble(), int.MinValue, int.MaxValue),
            JsonValueKind.True => 1,
            JsonValueKind.String when int.TryParse(value.GetString(), out int number) => number,
            _ => 0,
        };
    }
}
