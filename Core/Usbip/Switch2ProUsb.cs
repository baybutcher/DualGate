using System;
using System.Diagnostics;
using System.Text;

namespace DS4Windows.Usbip;

/// <summary>Проводной Nintendo Switch 2 Pro. Описание устройства и команды — VIIPER (GPL-3).</summary>
internal sealed class Switch2ProUsb(int place) : HidPadUsb
{
    private const int CommandEndpoint = 2, ReportSize = 64;
    private const byte CommonReport = 0x05, ProReport = 0x09, RumbleReport = 0x02;
    private const byte Buttons = 0x01, Sticks = 0x02, Motion = 0x04, Mouse = 0x10, Rumble = 0x20;
    private const int StickCenter = 0x800, StickMax = 0xFFF;

    private readonly object gate = new();
    private readonly long started = Stopwatch.GetTimestamp();
    // Состояние шлём сразу: настоящий геймпад ждёт команды, но её дают только Steam и игры с его поддержкой.
    private byte format = ProReport, features = Buttons | Sticks, allowed;
    private uint counter;

    protected override int InputEndpoint => 1;
    protected override int OutputEndpoint => 1;

    protected override byte[] DeviceDescriptor { get; } =
    [
        0x12, 0x01, 0x00, 0x02, 0xEF, 0x02, 0x01, 0x40,
        0x7E, 0x05, 0x69, 0x20,
        0x00, 0x02, 0x01, 0x02, 0x03, 0x01,
    ];

    protected override byte[] ConfigDescriptor =>
    [
        0x09, 0x02, 0x40, 0x00, 0x02, 0x01, 0x04, 0xC0, 0xFA,
        0x09, 0x04, 0x00, 0x00, 0x02, 0x03, 0x00, 0x00, 0x05,
        .. Hid,
        0x07, 0x05, 0x81, 0x03, ReportSize, 0x00, 0x04,
        0x07, 0x05, 0x01, 0x03, ReportSize, 0x00, 0x04,
        0x09, 0x04, 0x01, 0x00, 0x02, 0xFF, 0x00, 0x00, 0x06,
        0x07, 0x05, CommandEndpoint, 0x02, 0x40, 0x00, 0x00,
        0x07, 0x05, 0x80 | CommandEndpoint, 0x02, 0x40, 0x00, 0x00,
    ];

    protected override string[] Strings { get; } =
    [
        "Nintendo", "Switch 2 Pro Controller", $"{place:D2}",
        "Nintendo Switch 2 Pro Controller", "Nintendo Switch 2 Pro Controller", "Pro Controller",
    ];

    // Команды идут мимо HID, через стандартный WinUSB.
    protected override (int, string, string)? SystemDriver => (1, "WINUSB", "{7D8F1E5C-9D89-4E0D-A2F0-6D10F1F89A8F}");

    protected override byte[] ReportDescriptor => Report;

    private static readonly byte[] Report =
    [
        0x05, 0x01, 0x09, 0x05, 0xA1, 0x01,
        0x85, CommonReport, 0x05, 0xFF, 0x09, 0x01, 0x15, 0x00, 0x26, 0xFF, 0x00, 0x95, 0x3F, 0x75, 0x08, 0x81, 0x02,
        0x85, ProReport, 0x09, 0x01, 0x95, 0x02, 0x81, 0x02,
        0x05, 0x09, 0x19, 0x01, 0x29, 0x15, 0x25, 0x01, 0x95, 0x15, 0x75, 0x01, 0x81, 0x02,
        0x95, 0x01, 0x75, 0x03, 0x81, 0x03,
        0x05, 0x01, 0x09, 0x01, 0xA1, 0x00, 0x09, 0x30, 0x09, 0x31, 0x09, 0x33, 0x09, 0x35,
        0x26, 0xFF, 0x0F, 0x95, 0x04, 0x75, 0x0C, 0x81, 0x02, 0xC0,
        0x05, 0xFF, 0x09, 0x02, 0x26, 0xFF, 0x00, 0x95, 0x34, 0x75, 0x08, 0x81, 0x02,
        0x85, RumbleReport, 0x09, 0x01, 0x95, 0x3F, 0x91, 0x02,
        0xC0,
    ];

    // ---- Состояние ----

    /// <summary>Кнопка: байт и бит в отчёте DualShock 4, байт и бит в общем отчёте, байт и бит в отчёте Pro.</summary>
    private static readonly (int Byte, byte Bit, int Common, byte CommonBit, int Pro, byte ProBit)[] Map =
    [
        (5, 0x20, 0, 0x04, 0, 0x01), // B — крестик: кнопки совпадают по месту, а не по букве
        (5, 0x40, 0, 0x08, 0, 0x02), // A
        (5, 0x10, 0, 0x01, 0, 0x04), // Y
        (5, 0x80, 0, 0x02, 0, 0x08), // X
        (6, 0x02, 0, 0x40, 0, 0x10), // R
        (6, 0x08, 0, 0x80, 0, 0x20), // ZR
        (6, 0x20, 1, 0x02, 0, 0x40), // плюс
        (6, 0x80, 1, 0x04, 0, 0x80), // правый стик
        (6, 0x01, 2, 0x40, 1, 0x10), // L
        (6, 0x04, 2, 0x80, 1, 0x20), // ZL
        (6, 0x10, 1, 0x01, 1, 0x40), // минус
        (6, 0x40, 1, 0x08, 1, 0x80), // левый стик
        (7, 0x01, 1, 0x10, 2, 0x01), // Home
        (Extra, Switch2ProOutDevice.CAPTURE, 1, 0x20, 2, 0x02),
        (Extra, Switch2ProOutDevice.GR, 3, 0x01, 2, 0x04),
        (Extra, Switch2ProOutDevice.GL, 3, 0x02, 2, 0x08),
        (Extra, Switch2ProOutDevice.C, 1, 0x40, 2, 0x10),
    ];
    private const int Extra = Switch2ProOutDevice.EXTRA_BUTTONS + 1; // здесь отчёт с номером впереди

    public override void Show(byte[] ds4)
    {
        lock (gate)
        {
            var report = new byte[ReportSize];
            report[0] = format;
            counter++;
            bool common = format == CommonReport;
            int buttons = common ? 5 : 3;
            foreach (var key in Map)
                if ((ds4[key.Byte] & key.Bit) != 0)
                    report[buttons + (common ? key.Common : key.Pro)] |= common ? key.CommonBit : key.ProBit;

            // Крестовина у DS4 — направление по часовой стрелке от верха, 8 — отпущена.
            int way = ds4[5] & 0x0F;
            bool up = way is 7 or 0 or 1, right = way is 1 or 2 or 3, down = way is 3 or 4 or 5, left = way is 5 or 6 or 7;
            report[buttons + (common ? 2 : 1)] |= common
                ? (byte)((down ? 1 : 0) | (up ? 2 : 0) | (right ? 4 : 0) | (left ? 8 : 0))
                : (byte)((down ? 1 : 0) | (right ? 2 : 0) | (left ? 4 : 0) | (up ? 8 : 0));

            int sticks = common ? 11 : 6;
            Pack(report.AsSpan(sticks), Stick(ds4[1], false), Stick(ds4[2], true));
            Pack(report.AsSpan(sticks + 3), Stick(ds4[3], false), Stick(ds4[4], true));

            if (common) FillCommon(report, ds4);
            else
            {
                report[1] = (byte)counter;
                report[2] = 9 << 2 | 1; // полный заряд, кабель
                report[12] = (features & Rumble) != 0 ? (byte)0x38 : (byte)0x30;
            }
            Send(report);
        }
    }

    private void FillCommon(byte[] report, byte[] ds4)
    {
        const double gyro = 16.43 / 16, g = 4096.0 / 8192; // единиц на градус в секунду и на g: у Switch и у нас
        BitConverter.TryWriteBytes(report.AsSpan(1), counter);
        BitConverter.TryWriteBytes(report.AsSpan(0x20), (ushort)3800); // напряжение батареи, мВ
        report[0x22] = 0x20;
        report[0x2A] = 1;
        if ((features & Motion) == 0) return;
        BitConverter.TryWriteBytes(report.AsSpan(0x2B), (uint)Stopwatch.GetElapsedTime(started).TotalMicroseconds);
        // Оси датчиков: X та же, Y — это −Z, Z — это Y.
        void Put(int to, int from, double scale) =>
            BitConverter.TryWriteBytes(report.AsSpan(to), (short)Math.Clamp(BitConverter.ToInt16(ds4, from) * scale, short.MinValue, short.MaxValue));
        Put(0x31, 19, g);
        Put(0x33, 23, -g);
        Put(0x35, 21, g);
        Put(0x37, 13, gyro);
        Put(0x39, 17, -gyro);
        Put(0x3B, 15, gyro);
    }

    /// <summary>Из байта в 12 бит. Центр остаётся центром; вверх у Switch — больше, у DS4 — меньше.</summary>
    private static int Stick(byte value, bool flip)
    {
        int shift = value - 128;
        if (flip) shift = -shift;
        return Math.Clamp(StickCenter + (int)Math.Round(shift * (shift > 0 ? (StickMax - StickCenter) / (flip ? 128.0 : 127) : StickCenter / (flip ? 127.0 : 128))), 0, StickMax);
    }

    private static void Pack(Span<byte> to, int x, int y) =>
        (to[0], to[1], to[2]) = ((byte)x, (byte)(x >> 8 | (y & 0x0F) << 4), (byte)(y >> 4));

    // ---- Вибрация ----

    protected override byte[] ToDualShock4(byte[] data)
    {
        const int side = 16, sample = 5, full = 29000 >> 6; // сильнее Steam и игры не просят
        if (data.Length < 1 + 2 * side || data[0] != RumbleReport) return null;
        int heavy = 0, light = 0;
        // На каждую руку — счётчик и три замера, в каждом сила высокой и низкой частоты.
        for (int hand = 0; hand < 2; hand++)
        {
            for (int i = 0; i < 3; i++)
            {
                int at = 1 + hand * side + 1 + i * sample;
                ulong bits = BitConverter.ToUInt32(data, at) | (ulong)data[at + 4] << 32;
                light = Math.Max(light, (int)(bits >> 10 & 0x3FF));
                heavy = Math.Max(heavy, (int)(bits >> 30 & 0x3FF));
            }
        }
        static byte Level(int value) => (byte)Math.Min(value * 255 / full, 255);
        return [0x05, 1, 0, 0, Level(light), Level(heavy), 0, 0, 0, 0, 0];
    }

    // ---- Команды ----

    public override void Output(int endpoint, byte[] data)
    {
        if (endpoint == CommandEndpoint) Command(data);
        else base.Output(endpoint, data);
    }

    private void Command(byte[] data)
    {
        const byte flash = 0x02, usb = 0x03, feature = 0x0C;
        if (data.Length < 8) return;
        byte command = data[0], action = data[3], value = data.Length > 8 ? data[8] : (byte)0;
        byte[] answer = [];
        lock (gate)
        {
            switch (command, action)
            {
                case (flash, 0x01) when data.Length >= 16:
                    uint address = BitConverter.ToUInt32(data, 12);
                    answer = [0x40, 0, 0, 0, .. BitConverter.GetBytes(address), .. Memory(address)];
                    break;
                case (usb, 0x03) or (usb, 0x0D): answer = [1, 0, 0, 0]; break; // начать передачу: она уже идёт
                case (usb, 0x0A):
                    if (value is CommonReport or ProReport) format = value;
                    break;
                case (feature, 0x01):
                    byte Has(byte part, byte kind) => (value & part) != 0 ? kind : (byte)0;
                    answer = [0, 0, 0, 0, Has(Buttons, 7), Has(Sticks, 7), Has(Motion, 1), 0, Has(Mouse, 3), Has(Rumble, 3), 0, 0];
                    break;
                case (feature, _):
                    byte asked = allowed == 0 ? value : (byte)(value & allowed);
                    if (action == 0x02) allowed = value;
                    else if (action == 0x03) allowed = features = 0;
                    else if (action == 0x04) features |= asked;
                    else if (action == 0x05) features &= (byte)~asked;
                    answer = [0, 0, 0, 0];
                    break;
            }
        }
        Session?.PushAnswer(CommandEndpoint, [command, 1, data[2], action, 0x10, 0x78, 0, 0, .. answer]);
    }

    /// <summary>Память геймпада: серийный номер и калибровка. Поправок датчикам и стикам не нужно.</summary>
    private byte[] Memory(uint address)
    {
        var block = new byte[0x40];
        switch (address)
        {
            case 0x13000:
                Encoding.ASCII.GetBytes($"DS4WINDOWS-NS2-{place:D2}").CopyTo(block, 2);
                break;
            case 0x13080 or 0x130C0: // стики: центр, ход вверх, ход вниз
                Pack(block.AsSpan(0x28), StickCenter, StickCenter);
                Pack(block.AsSpan(0x2B), StickMax - StickCenter, StickMax - StickCenter);
                Pack(block.AsSpan(0x2E), StickCenter, StickCenter);
                break;
        }
        return block;
    }
}
