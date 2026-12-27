using System;
using System.Collections.Generic;
using System.Text;

namespace DS4Windows.Usbip;

/// <summary>
/// Проводной DualSense или DualSense Edge: кнопки, датчики, тачпад, вибрация, курки, подсветка и звуковая карта.
/// Описание устройства — ZerkSense5 (MIT).
/// </summary>
internal sealed class DualSenseUsb(int place, bool edge, bool sound) : PlayStationUsb(place)
{
    // Биты первого байта признаков: какой курок меняет игра. Дальше место его эффекта в отчёте.
    private static readonly (byte Flag, int Offset)[] Triggers = [(0x08, 22), (0x04, 11)];

    private const byte OutputReport = 0x02;

    private static readonly byte[] Standard = Describe(edge: false), Edge = Describe(edge: true);

    protected override byte[] ReportDescriptor => edge ? Edge : Standard;

    protected override byte[] DeviceDescriptor =>
    [
        0x12, 0x01, 0x00, 0x02, 0x00, 0x00, 0x00, 0x40,
        0x4C, 0x05, edge ? (byte)0xF2 : (byte)0xE6, edge ? (byte)0x0D : (byte)0x0C,
        0x00, 0x01, 0x01, 0x02, 0x00, 0x01,
    ];

    public override DualSenseSound Sound { get; } = sound ? new DualSenseSound() : null;

    /// <summary>Игра задала эффект курка: 0 — L2, 1 — R2.</summary>
    public event GameTriggerHandler TriggerReceived;

    protected override byte[] ConfigDescriptor
    {
        get
        {
            byte number = sound ? (byte)DualSenseSound.HidInterface : (byte)0;
            byte[] body =
            [
                .. sound ? DualSenseSound.Interfaces : [],
                0x09, 0x04, number, 0x00, 0x02, 0x03, 0x00, 0x00, 0x00,
                .. Hid,
                0x07, 0x05, 0x84, 0x03, 0x40, 0x00, 0x04,
                0x07, 0x05, (byte)OutputEndpoint, 0x03, 0x40, 0x00, 0x04,
            ];
            int size = 9 + body.Length;
            return [0x09, 0x02, (byte)size, (byte)(size >> 8), (byte)(number + 1), 0x01, 0x00, 0xC0, 0xFA, .. body];
        }
    }

    protected override string[] Strings =>
        ["Sony Interactive Entertainment", edge ? "DualSense Edge Wireless Controller" : "DualSense Wireless Controller"];

    private static byte[] Describe(bool edge)
    {
        List<byte> report =
        [
            0x05, 0x01, 0x09, 0x05, 0xA1, 0x01,
            0x85, 0x01,
            0x09, 0x30, 0x09, 0x31, 0x09, 0x32, 0x09, 0x35, 0x09, 0x33, 0x09, 0x34,
            0x15, 0x00, 0x26, 0xFF, 0x00, 0x75, 0x08, 0x95, 0x06, 0x81, 0x02,
            0x06, 0x00, 0xFF, 0x09, 0x20, 0x95, 0x01, 0x81, 0x02,
            0x05, 0x01, 0x09, 0x39, 0x15, 0x00, 0x25, 0x07, 0x35, 0x00, 0x46, 0x3B, 0x01,
            0x65, 0x14, 0x75, 0x04, 0x95, 0x01, 0x81, 0x42, 0x65, 0x00,
            0x05, 0x09, 0x19, 0x01, 0x29, 0x0F, 0x15, 0x00, 0x25, 0x01, 0x75, 0x01, 0x95, 0x0F, 0x81, 0x02,
            0x06, 0x00, 0xFF, 0x09, 0x21, 0x95, 0x0D, 0x81, 0x02,
            0x06, 0x00, 0xFF, 0x09, 0x22, 0x15, 0x00, 0x26, 0xFF, 0x00, 0x75, 0x08, 0x95, 0x34, 0x81, 0x02,
            0x85, 0x02, 0x09, 0x23, 0x95, edge ? (byte)0x3F : (byte)0x2F, 0x91, 0x02,
        ];
        (byte Id, byte Usage, byte Size)[] features =
        [
            (0x05, 0x33, 0x28), (0x08, 0x34, 0x2F), (0x09, 0x24, 0x13), (0x0A, 0x25, 0x1A),
            (0x20, 0x26, 0x3F), (0x21, 0x27, 0x04),
            (0x22, 0x40, 0x3F), (0x80, 0x28, 0x3F), (0x81, 0x29, 0x3F), (0x82, 0x2A, 0x09),
            (0x83, 0x2B, 0x3F), (0x84, 0x2C, 0x3F), (0x85, 0x2D, 0x02), (0xA0, 0x2E, 0x01),
            (0xE0, 0x2F, 0x3F), (0xF0, 0x30, 0x3F), (0xF1, 0x31, 0x3F), (0xF2, 0x32, 0x0F),
            (0xF4, 0x35, 0x3F), (0xF5, 0x36, 0x03),
        ];
        foreach (var (id, usage, size) in features) report.AddRange([0x85, id, 0x09, usage, 0x95, size, 0xB1, 0x02]);
        report.Add(0xC0);
        return [.. report];
    }

    protected override byte[] Feature(int id) => id switch
    {
        0x05 => Fill(41, [0x05, .. Calibration]),
        0x09 => Fill(20, [0x09, .. Address, 0x08, 0x25, 0x00]),
        0x20 => Firmware(),
        0x22 => Fill(64, [0x22]),
        _ => null,
    };

    private static byte[] Firmware()
    {
        byte[] info = Fill(64, [0x20, .. Encoding.ASCII.GetBytes("Jul  4 202510:15:33"), 0x03, 0x00, 0x04, 0x00, 0x13, 0x04, 0x00, 0x00, 0x2A, 0x00, 0x10, 0x01]);
        (info[44], info[45]) = (0x30, 0x06); // прошивка 6.30: игры включают вибрацию новым способом, в полную силу
        return info;
    }

    private static byte[] Fill(int size, byte[] start)
    {
        var data = new byte[size];
        start.CopyTo(data, 0);
        return data;
    }

    protected override byte[] ToDualShock4(byte[] data)
    {
        if (data.Length < 48 || data[0] != OutputReport) return null;
        for (int side = 0; side < Triggers.Length; side++)
            if ((data[1] & Triggers[side].Flag) != 0) TriggerReceived?.Invoke(side, data.AsSpan(Triggers[side].Offset, TriggerBlock.Size).ToArray());
        // Вибрация включается битами 0–1, на новых прошивках — битом 2 третьего байта признаков.
        bool rumble = (data[1] & 0x03) != 0 || (data[39] & 0x04) != 0, light = (data[2] & 0x04) != 0;
        if (!rumble && !light) return null;
        return [0x05, (byte)((rumble ? 1 : 0) | (light ? 2 : 0)), 0, 0, data[3], data[4], data[45], data[46], data[47], 0, 0];
    }
}
