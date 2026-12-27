using DS4Windows;
using DS4Windows.InputDevices;

namespace DualGateTests;

[TestClass]
public class XboxInputTests
{
    private static byte[] Report(ushort buttons, byte left, byte right, short lx, short ly, short rx, short ry, bool share = false)
    {
        var data = new byte[XusbState.Length];
        data[2] = 1;
        BitConverter.TryWriteBytes(data.AsSpan(5), 77u);
        BitConverter.TryWriteBytes(data.AsSpan(11), buttons);
        (data[13], data[14], data[28]) = (left, right, (byte)(share ? 1 : 0));
        short[] axes = [lx, ly, rx, ry];
        for (int i = 0; i < 4; i++) BitConverter.TryWriteBytes(data.AsSpan(15 + i * 2), axes[i]);
        return data;
    }

    [TestMethod]
    public void RestIsTheCentre()
    {
        var state = new DS4State();
        var report = new XusbState(Report(0, 0, 0, 0, 0, 0, 0));
        report.CopyTo(state);
        Assert.IsTrue(report.Connected);
        Assert.AreEqual(77u, report.Packet);
        CollectionAssert.AreEqual(new byte[] { 128, 128, 128, 128 }, new[] { state.LX, state.LY, state.RX, state.RY });
        Assert.IsFalse(state.L2Btn || state.R2Btn || state.Cross || state.PS || state.Capture);
    }

    [TestMethod]
    public void AxesReachTheEnds()
    {
        var state = new DS4State();
        new XusbState(Report(0, 255, 1, short.MaxValue, short.MaxValue, short.MinValue, short.MinValue)).CopyTo(state);
        CollectionAssert.AreEqual(new byte[] { 255, 0, 0, 255, 255, 1 }, new[] { state.LX, state.LY, state.RX, state.RY, state.L2, state.R2 });
    }

    [TestMethod]
    public void EveryButtonIsOnItsPlace()
    {
        (int Mask, Func<DS4State, bool> Get)[] buttons =
        [
            (0x0001, s => s.DpadUp), (0x0002, s => s.DpadDown), (0x0004, s => s.DpadLeft), (0x0008, s => s.DpadRight),
            (0x0010, s => s.Options), (0x0020, s => s.Share), (0x0040, s => s.L3), (0x0080, s => s.R3), (0x0100, s => s.L1), (0x0200, s => s.R1),
            (0x0400, s => s.PS), (0x1000, s => s.Cross), (0x2000, s => s.Circle), (0x4000, s => s.Square), (0x8000, s => s.Triangle),
        ];
        foreach (var (mask, _) in buttons)
        {
            var state = new DS4State();
            new XusbState(Report((ushort)mask, 0, 0, 0, 0, 0, 0)).CopyTo(state);
            foreach (var (other, get) in buttons) Assert.AreEqual(mask == other, get(state), $"{mask:X4} / {other:X4}");
        }
        var shared = new DS4State();
        new XusbState(Report(0, 0, 0, 0, 0, 0, 0, share: true)).CopyTo(shared);
        Assert.IsTrue(shared.Capture);
    }

    [TestMethod]
    public void OldReportIsReadToo()
    {
        var data = new byte[XusbState.OldLength];
        data[0] = 1;
        data[3] = 5;
        data[9] = 0x10; // A
        data[10] = 200;
        BitConverter.TryWriteBytes(data.AsSpan(18), short.MaxValue);
        var state = new DS4State();
        var report = new XusbState(data);
        report.CopyTo(state);
        Assert.IsTrue(report.Connected && state.Cross && state.L2 == 200 && state.RY == 0 && report.Packet == 5);
    }

    [TestMethod]
    public void VirtualControllersAreRecognized()
    {
        const string board = @"ACPI\PNP0A08\0";
        Assert.IsFalse(XusbDevice.IsVirtual([@"USB\VID_045E&PID_028E\1", @"USB\ROOT_HUB30\4", @"PCI\VEN_8086\3", board]));
        Assert.IsFalse(XusbDevice.IsVirtual([@"HID\{00001124-0000-1000-8000-00805F9B34FB}_VID&0002045E_PID&02FD&IG_00\A", @"BTHENUM\X", @"BTH\MS_BTHBRB\1", @"USB\VID_8087&PID_0A2B\1", @"PCI\VEN_8086\3"]));
        Assert.IsTrue(XusbDevice.IsVirtual([@"USB\VID_045E&PID_028E\01", @"ROOT\SYSTEM\0002", @"HTREE\ROOT\0"])); // ViGEmBus
        Assert.IsTrue(XusbDevice.IsVirtual([@"USB\VID_045E&PID_0B12\1", @"USB\ROOT_HUB30\1", @"ROOT\USB\0000", @"HTREE\ROOT\0"])); // usbip
        Assert.IsTrue(XusbDevice.IsVirtual([]));
    }

    [TestMethod]
    public void NamesOfDevicesAreParsed()
    {
        const string classic = @"BTHENUM\{00001124-0000-1000-8000-00805f9b34fb}_VID&0002045e_PID&02fd\7&1a2b3c4d&0&98B6E9112233_C00000000";
        const string le = @"BTHLEDEVICE\{00001812-0000-1000-8000-00805f9b34fb}_Dev_VID&02045e_PID&0b13_REV&0509_aabbccddeeff\8&1&0&0012";
        Assert.AreEqual((0x045E, 0x02FD), XusbDevice.NumbersOf(classic));
        Assert.AreEqual((0x045E, 0x0B13), XusbDevice.NumbersOf(le));
        Assert.AreEqual((0x045E, 0x028E), XusbDevice.NumbersOf(@"USB\VID_045E&PID_028E\1&2"));
        Assert.AreEqual("98:B6:E9:11:22:33", XusbDevice.AddressOf([@"HID\X", classic]));
        Assert.AreEqual("AA:BB:CC:DD:EE:FF", XusbDevice.AddressOf([le]));
        Assert.IsNull(XusbDevice.AddressOf([@"USB\VID_045E&PID_028E\98B6E9112233"]));
    }
}
