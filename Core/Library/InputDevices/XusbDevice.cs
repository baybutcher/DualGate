using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace DS4Windows.InputDevices
{
    /// <summary>What an Xbox controller reports. Offsets are those of the XUSB driver interface that XInput itself uses.</summary>
    public readonly struct XusbState
    {
        public const int OldLength = 20, Length = 29;

        public readonly bool Connected;
        public readonly uint Packet;
        public readonly ushort Buttons;
        public readonly byte LeftTrigger, RightTrigger;
        public readonly short LX, LY, RX, RY;
        /// <summary>The Share button of Xbox Series controllers. The old report does not have it.</summary>
        public readonly bool Share;

        public XusbState(ReadOnlySpan<byte> data)
        {
            bool old = data.Length < Length;
            int at = old ? 8 : 11;
            Connected = data[old ? 0 : 2] == 1;
            Packet = BinaryPrimitives.ReadUInt32LittleEndian(data[(old ? 3 : 5)..]);
            Buttons = BinaryPrimitives.ReadUInt16LittleEndian(data[at..]);
            LeftTrigger = data[at + 2];
            RightTrigger = data[at + 3];
            LX = BinaryPrimitives.ReadInt16LittleEndian(data[(at + 4)..]);
            LY = BinaryPrimitives.ReadInt16LittleEndian(data[(at + 6)..]);
            RX = BinaryPrimitives.ReadInt16LittleEndian(data[(at + 8)..]);
            RY = BinaryPrimitives.ReadInt16LittleEndian(data[(at + 10)..]);
            Share = !old && (data[28] & 1) != 0;
        }

        public void CopyTo(DS4State state)
        {
            int buttons = Buttons;
            bool Pressed(int mask) => (buttons & mask) != 0;

            state.DpadUp = Pressed(0x0001);
            state.DpadDown = Pressed(0x0002);
            state.DpadLeft = Pressed(0x0004);
            state.DpadRight = Pressed(0x0008);
            state.Options = Pressed(0x0010);
            state.Share = Pressed(0x0020);
            state.L3 = Pressed(0x0040);
            state.R3 = Pressed(0x0080);
            state.L1 = Pressed(0x0100);
            state.R1 = Pressed(0x0200);
            state.PS = Pressed(0x0400);
            state.Cross = Pressed(0x1000);
            state.Circle = Pressed(0x2000);
            state.Square = Pressed(0x4000);
            state.Triangle = Pressed(0x8000);
            state.Capture = Share;

            state.L2 = state.L2Raw = LeftTrigger;
            state.R2 = state.R2Raw = RightTrigger;
            state.L2Btn = LeftTrigger > 0;
            state.R2Btn = RightTrigger > 0;

            state.LX = Axis(LX);
            state.LY = Axis(-LY);
            state.RX = Axis(RX);
            state.RY = Axis(-RY);
        }

        // The centre is 128. Vertical axes of a DS4 grow downwards.
        private static byte Axis(int value) => (byte)((Math.Min(value, short.MaxValue) - short.MinValue) >> 8);
    }

    /// <summary>
    /// An Xbox controller. Windows drivers give every one of them, wired or Bluetooth, the same XUSB interface.
    /// It is read directly and not through XInput: XInput only knows four slot numbers and does not tell which device is behind them,
    /// so our own virtual controller could not be told from a real one.
    /// </summary>
    public sealed partial class XusbDevice : HidDevice
    {
        private static readonly Guid InterfaceGuid = new("EC87F1E3-C13B-4100-B5F7-8B84D54260CB");
        private const uint GetInformation = 0x80006000, GetState = 0x8000E00C, SetState = 0x8000A010,
            GetBattery = 0x8000E018, PowerDown = 0x8000A01C;
        private const int Microsoft = 0x045E, CommonProduct = 0x02FF; // the driver of Xbox One and Series gives this number to all of them

        private readonly byte index;
        private readonly ushort version;
        private SafeFileHandle outputHandle; // sending a rumble over Bluetooth takes time and must not delay the input

        private XusbDevice(string path, string name, HidDeviceAttributes attributes, byte index, ushort version, string serial,
            ConnectionType connection, string[] instanceIds) : base(path, name, null, attributes)
        {
            this.index = index;
            this.version = version;
            Serial = serial;
            Connection = connection;
            InstanceIds = instanceIds;
        }

        public string Serial { get; }
        public ConnectionType Connection { get; }

        /// <summary>One wireless receiver of Xbox 360 serves four controllers.</summary>
        public override string Id => index == 0 ? DevicePath : $"{DevicePath}#{index}";
        public override IReadOnlyList<string> InstanceIds { get; }

        public bool HasShare => Attributes.VendorId == Microsoft && Attributes.ProductId is 0x0B12 or 0x0B13;

        // ---- Search ----

        /// <summary>Real controllers only: virtual ones, ours or of another program, never get here.</summary>
        internal static List<XusbDevice> Enumerate()
        {
            var found = new List<XusbDevice>();
            Span<byte> info = stackalloc byte[12];
            foreach (string path in Paths())
            {
                string node = Global.GetInstanceIdFromDevicePath(path);
                var chain = Chain(node);
                if (IsVirtual(chain))
                {
                    if (Global.DeviceOptions.VerboseLogMessages) AppLogger.LogToGui($"Xbox controller {node} is virtual, skipped", false);
                    continue;
                }

                using var handle = Open(path);
                if (handle.IsInvalid || !Send(handle, GetInformation, default, info, out int length) || length < 3) continue;
                ushort version = BinaryPrimitives.ReadUInt16LittleEndian(info);
                int count = Math.Clamp((int)info[2], 1, 4);

                string body = chain.FirstOrDefault(IsBody) ?? node;
                var (vendor, product) = chain.Select(NumbersOf).FirstOrDefault(n => n.Vendor != 0 && n != (Microsoft, CommonProduct));
                if (vendor == 0) (vendor, product) = (Microsoft, CommonProduct);
                var attributes = new HidDeviceAttributes(new NativeMethods.HIDD_ATTRIBUTES { VendorID = (ushort)vendor, ProductID = (ushort)product });
                bool bluetooth = chain.Any(IsBluetooth);
                bool shared = count > 1 || (vendor, product) is (Microsoft, 0x02E6 or 0x02FE); // a receiver, its number is not that of the controller
                string[] ids = Related(node, chain, shared);

                for (byte i = 0; i < count; i++)
                {
                    if (count > 1 && !(ReadState(handle, version, i, out var state) && state.Connected)) continue;
                    string serial = AddressOf(chain) ?? FakeSerial(shared ? $"{node}#{i}" : body);
                    found.Add(new XusbDevice(path, NameOf(vendor, product, body), attributes, i, version, serial,
                        bluetooth ? ConnectionType.BT : ConnectionType.USB, ids));
                }
            }
            return [.. found.OrderBy(d => d.Connection)];
        }

        /// <summary>The device and everything it is connected through, up to the root.</summary>
        private static List<string> Chain(string id)
        {
            var chain = new List<string>();
            for (; !string.IsNullOrEmpty(id) && chain.Count < 32; id = Global.GetStringDeviceProperty(id, NativeMethods.DEVPKEY_Device_Parent)) chain.Add(id);
            return chain;
        }

        /// <summary>
        /// A real controller is connected to a bus of the motherboard. What hangs on a software driver (ViGEm, usbip and the like) is virtual,
        /// and so is anything whose way to the bus is unknown: reading our own output would be an endless loop.
        /// </summary>
        internal static bool IsVirtual(IEnumerable<string> chain)
        {
            foreach (string id in chain)
            {
                if (Starts(id, @"PCI\") || Starts(id, "ACPI")) return false;
                if (!Starts(id, @"ROOT\")) continue;
                // VirtualHere passes a real controller from another computer
                return Global.GetStringArrayDeviceProperty(id, NativeMethods.DEVPKEY_Device_HardwareIds)
                    ?.Contains(@"ROOT\VHUSB3HC", StringComparer.OrdinalIgnoreCase) != true;
            }
            return true;
        }

        private static bool Starts(string id, string prefix) => id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);

        internal static bool IsBluetooth(string id) => Starts(id, "BTH") || Starts(id, @"HID\{0000");

        // The USB device itself and not one of the parts it is split into
        private static bool IsBody(string id) => Starts(id, @"USB\VID_") && !id.Contains("&IG_", StringComparison.OrdinalIgnoreCase)
            && !id.Contains("&MI_", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Everything that has to be hidden together: games find the controller through XInput, through HID and through the Xbox One driver.
        /// </summary>
        private static string[] Related(string node, List<string> chain, bool shared)
        {
            var ids = new List<string> { node };
            void AddChildren(string id)
            {
                foreach (string child in Global.GetStringArrayDeviceProperty(id, NativeMethods.DEVPKEY_Device_Children) ?? [])
                {
                    if (child.Length == 0 || ids.Contains(child)) continue;
                    ids.Add(child);
                    AddChildren(child);
                }
            }
            AddChildren(node);
            // Then up to the controller itself. What is above it, a hub or a receiver, belongs to others as well.
            if (IsBody(node)) return [.. ids];
            foreach (string id in chain.Skip(1))
            {
                bool body = IsBody(id);
                if (body && shared || NumbersOf(id).Vendor == 0) break;
                ids.Add(id);
                if (body) break;
            }
            return [.. ids];
        }

        private static string NameOf(int vendor, int product, string body) => (vendor, product) switch
        {
            (Microsoft, 0x028E or 0x028F or 0x0291 or 0x0719 or 0x02A1) => "Xbox 360",
            (Microsoft, 0x0B12 or 0x0B13) => "Xbox Series",
            (Microsoft, 0x02D1 or 0x02DD or 0x02E0 or 0x02EA or 0x02FD or 0x0B20) => "Xbox One",
            (Microsoft, 0x02E3 or 0x0B00 or 0x0B05 or 0x0B22) => "Xbox Elite",
            (Microsoft, _) => "Xbox",
            _ => Global.GetStringDeviceProperty(body, NativeMethods.DEVPKEY_Device_BusReportedDeviceDesc)?.Trim() is { Length: > 0 } name ? name : "Xbox",
        };

        // Bluetooth has an address of its own. A USB device has a number or, if the maker gave none, its port.
        internal static string AddressOf(IEnumerable<string> chain) =>
            chain.Where(id => Starts(id, "BTH")).Select(id => Address().Match(id)).FirstOrDefault(m => m.Success) is { } match ? Colons(match.Value) : null;

        private static string FakeSerial(string id) => Colons(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id.ToUpperInvariant())))[..12]);

        private static string Colons(string digits) => string.Join(':', digits.ToUpperInvariant().Chunk(2).Select(pair => new string(pair)));

        /// <summary>Numbers of the maker and the model from the name of a device. Zeros if there are none.</summary>
        public static (int Vendor, int Product) NumbersOf(string id)
        {
            var match = Numbers().Match(id);
            return match.Success ? (Convert.ToInt32(match.Groups[1].Value, 16), Convert.ToInt32(match.Groups[2].Value, 16)) : (0, 0);
        }

        // USB: VID_054C&PID_05C4. Bluetooth: _VID&0002054c_PID&09cc, the number of the maker follows the number of its source.
        [GeneratedRegex(@"VID(?:_|&[0-9A-F]{4}|&[0-9A-F]{2}(?=[0-9A-F]{4}_))([0-9A-F]{4}).*?PID[_&]([0-9A-F]{4})", RegexOptions.IgnoreCase)]
        private static partial Regex Numbers();

        // ..._REV&0903_98B6E9112233\... or ...&0&98B6E9112233_C00000000. The tail of a service number follows a hyphen.
        [GeneratedRegex(@"(?<![0-9A-F-])[0-9A-F]{12}(?![0-9A-F])", RegexOptions.IgnoreCase)]
        private static partial Regex Address();

        // ---- Exchange ----

        protected override SafeFileHandle OpenHandle(string devicePathName, bool isExclusive, bool enumerate)
        {
            outputHandle?.Dispose();
            outputHandle = Open(devicePathName);
            return Open(devicePathName);
        }

        public override void CloseDevice()
        {
            base.CloseDevice();
            SafeReadHandle?.Dispose();
            outputHandle?.Dispose();
        }

        internal bool TryRead(out XusbState state) => ReadState(SafeReadHandle, version, index, out state) && state.Connected;

        private static bool ReadState(SafeFileHandle handle, ushort version, byte index, out XusbState state)
        {
            bool old = version < 0x0101;
            Span<byte> data = stackalloc byte[old ? XusbState.OldLength : XusbState.Length];
            bool read = Send(handle, GetState, old ? [index] : [0x01, 0x01, index], data, out int length) && length == data.Length;
            state = read ? new XusbState(data) : default;
            return read;
        }

        internal bool Vibrate(byte heavy, byte light) => Send(outputHandle, SetState, [index, 0, heavy, light, 2], default, out _);

        /// <summary>Charge in percent: the driver only tells one of four levels. Null if there is no battery or nothing is known.</summary>
        internal int? ReadBattery()
        {
            Span<byte> data = stackalloc byte[4];
            if (version < 0x0102 || !Send(outputHandle, GetBattery, [0x02, 0x01, index, 0], data, out int length) || length < 4) return null;
            if (data[2] is not (2 or 3)) return null; // alkaline or rechargeable
            return data[3] switch { 0 => 5, 1 => 30, 2 => 60, _ => 100 };
        }

        internal bool PowerOff() => version >= 0x0102 && Send(outputHandle, PowerDown, [0x02, 0x01, index], default, out _);

        private static SafeFileHandle Open(string path) => CreateFileW(path, 0xC0000000, 3, IntPtr.Zero, 3, 0x80, IntPtr.Zero);

        private static unsafe bool Send(SafeFileHandle handle, uint code, ReadOnlySpan<byte> input, Span<byte> output, out int length)
        {
            length = 0;
            if (handle is null || handle.IsClosed || handle.IsInvalid) return false;
            try
            {
                fixed (byte* from = input, to = output)
                    return DeviceIoControl(handle, code, from, input.Length, to, output.Length, out length, IntPtr.Zero);
            }
            catch (ObjectDisposedException) // closed by another thread
            {
                return false;
            }
        }

        private static string[] Paths()
        {
            var guid = InterfaceGuid;
            // The list may grow between the two calls
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (CM_Get_Device_Interface_List_SizeW(out uint length, ref guid, null, 0) != 0 || length <= 1) return [];
                var buffer = new char[length];
                if (CM_Get_Device_Interface_ListW(ref guid, null, buffer, length, 0) == 0)
                    return new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries);
            }
            return [];
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern unsafe bool DeviceIoControl(SafeFileHandle device, uint code, byte* input, int inputLength, byte* output, int outputLength,
            out int length, IntPtr overlapped);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern uint CM_Get_Device_Interface_List_SizeW(out uint length, ref Guid guid, string device, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern uint CM_Get_Device_Interface_ListW(ref Guid guid, string device, [Out] char[] buffer, uint length, uint flags);
    }
}
