using System;
using System.Runtime.InteropServices;
using System.Threading;
using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.Xbox360;

namespace DS4Windows.Usbip;

/// <summary>Геймпад Xbox, которому ядро присылает отчёт Xbox 360.</summary>
internal abstract class XboxUsb : UsbDevice
{
    /// <summary>Сила сильного и слабого мотора.</summary>
    public event Action<byte, byte> Rumble;

    /// <summary>Место в XInput, 0–3. null — Windows его не сообщила.</summary>
    public virtual int? Player => null;

    /// <summary>Windows закончила знакомство с геймпадом.</summary>
    public ManualResetEventSlim Ready { get; } = new();

    public abstract void Show(byte[] report);

    protected void OnRumble(byte heavy, byte light) => Rumble?.Invoke(heavy, light);
}

/// <summary>Проводной геймпад Xbox 360: с ним работает штатный драйвер Windows. Описание устройства — GP2040-CE (MIT).</summary>
internal sealed class Xbox360Usb(int place) : XboxUsb
{
    private const int CommandEndpoint = 2;

    protected override byte[] DeviceDescriptor { get; } =
        [
            0x12, 0x01, 0x00, 0x02,
            0xFF, 0xFF, 0xFF, 0x40,
            0x5E, 0x04, 0x8E, 0x02,
            0x14, 0x01,
            0x01, 0x02, 0x03, 0x01,
        ];

    protected override byte[] ConfigDescriptor { get; } =
        [
            0x09, 0x02, 0x99, 0x00, 0x04, 0x01, 0x00, 0xA0, 0xFA,
            0x09, 0x04, 0x00, 0x00, 0x02, 0xFF, 0x5D, 0x01, 0x00,
            0x11, 0x21, 0x00, 0x01, 0x01, 0x25, 0x81, 0x14, 0x00, 0x00, 0x00, 0x00, 0x13, 0x02, 0x08, 0x00, 0x00,
            0x07, 0x05, 0x81, 0x03, 0x20, 0x00, 0x01,
            0x07, 0x05, 0x02, 0x03, 0x20, 0x00, 0x08,
            0x09, 0x04, 0x01, 0x00, 0x04, 0xFF, 0x5D, 0x03, 0x00,
            0x1B, 0x21, 0x00, 0x01, 0x01, 0x01, 0x83, 0x40, 0x01, 0x04, 0x20, 0x16, 0x85, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x00, 0x16, 0x06, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x07, 0x05, 0x83, 0x03, 0x20, 0x00, 0x02,
            0x07, 0x05, 0x04, 0x03, 0x20, 0x00, 0x04,
            0x07, 0x05, 0x85, 0x03, 0x20, 0x00, 0x40,
            0x07, 0x05, 0x06, 0x03, 0x20, 0x00, 0x10,
            0x09, 0x04, 0x02, 0x00, 0x01, 0xFF, 0x5D, 0x02, 0x00,
            0x09, 0x21, 0x00, 0x01, 0x01, 0x22, 0x86, 0x03, 0x00,
            0x07, 0x05, 0x86, 0x03, 0x20, 0x00, 0x10,
            0x09, 0x04, 0x03, 0x00, 0x00, 0xFF, 0xFD, 0x13, 0x04,
            0x06, 0x41, 0x00, 0x01, 0x01, 0x03,
        ];

    protected override string[] Strings { get; } =
        ["©Microsoft Corporation", "Controller", $"DS4W{place:D4}", "Xbox Security Method 3, Version 1.00, © 2005 Microsoft Corporation. All rights reserved."];

    protected override int InputEndpoint => 1;

    /// <summary>Место в XInput Windows сообщает огоньком на геймпаде.</summary>
    public override int? Player => player;
    private int? player;

    // Настоящий геймпад тоже молчит, пока ничего не меняется.
    public override void Show(byte[] report)
    {
        if (!report.AsSpan().SequenceEqual(Input)) Send([.. report]);
    }

    public override void Output(int endpoint, byte[] data)
    {
        if (endpoint != CommandEndpoint) return;
        if (data is [0x00, 0x08, _, var heavy, var light, ..]) OnRumble(heavy, light);
        else if (data is [0x01, 0x03, >= 0x02 and <= 0x09 and var lamp, ..])
        {
            player = (lamp - 2) % 4;
            Ready.Set();
        }
    }
}

/// <summary>То же управление, что у контроллера ViGEm, поверх usbip. Реализовано то, чем пользуется ядро.</summary>
internal sealed class UsbipXbox(Func<int, XboxUsb> create) : IXbox360Controller
{
    private const int ReadyTimeout = 2000;

    // Отчёт геймпада: вид 0, длина 20, кнопки, курки, стики.
    private readonly byte[] report = [0x00, 0x14, .. new byte[18]];
    private XboxUsb device;

    public event Xbox360FeedbackReceivedEventHandler FeedbackReceived;

    public bool AutoSubmitReport { get; set; }

    public ref byte LeftTrigger => ref report[4];
    public ref byte RightTrigger => ref report[5];
    public ref short LeftThumbX => ref Axis(0);
    public ref short LeftThumbY => ref Axis(1);
    public ref short RightThumbX => ref Axis(2);
    public ref short RightThumbY => ref Axis(3);

    public ushort ButtonState => BitConverter.ToUInt16(report, 2);
    public int UserIndex => device?.Player ?? throw new InvalidOperationException("Windows has not reported the player number");

    public void SetButtonsFull(ushort buttons) => BitConverter.TryWriteBytes(report.AsSpan(2), buttons);

    public void Connect()
    {
        UsbipBus.Connect(create, out var created);
        device = (XboxUsb)created;
        device.Rumble += (heavy, light) => FeedbackReceived?.Invoke(this, new Xbox360FeedbackReceivedEventArgs(heavy, light, (byte)(device.Player ?? 0)));
        device.Ready.Wait(ReadyTimeout); // ядро спросит номер сразу после подключения
        SubmitReport();
    }

    public void Disconnect()
    {
        if (device is null) return;
        UsbipBus.Disconnect(device);
        device = null;
    }

    public void ResetReport() => Array.Clear(report, 2, report.Length - 2);

    public void SubmitReport() => device?.Show(report);

    private ref short Axis(int number) => ref MemoryMarshal.Cast<byte, short>(report.AsSpan(6))[number];

    int IVirtualGamepad.ButtonCount => throw new NotSupportedException();
    int IVirtualGamepad.AxisCount => throw new NotSupportedException();
    int IVirtualGamepad.SliderCount => throw new NotSupportedException();
    void IVirtualGamepad.SetButtonState(int index, bool pressed) => throw new NotSupportedException();
    void IVirtualGamepad.SetAxisValue(int index, short value) => throw new NotSupportedException();
    void IVirtualGamepad.SetSliderValue(int index, byte value) => throw new NotSupportedException();
    void IXbox360Controller.SetButtonState(Xbox360Button button, bool pressed) => throw new NotSupportedException();
    void IXbox360Controller.SetAxisValue(Xbox360Axis axis, short value) => throw new NotSupportedException();
    void IXbox360Controller.SetSliderValue(Xbox360Slider slider, byte value) => throw new NotSupportedException();
}
