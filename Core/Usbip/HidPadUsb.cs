using System;
using System.Linq;

namespace DS4Windows.Usbip;

/// <summary>Геймпад стандартного класса HID, которому ядро присылает отчёт DualShock 4.</summary>
internal abstract class HidPadUsb : UsbDevice
{
    protected abstract int OutputEndpoint { get; }
    protected abstract byte[] ReportDescriptor { get; }

    /// <summary>Ответ на запрос отчёта с настройками или null, если такого нет.</summary>
    protected virtual byte[] Feature(int id) => null;

    /// <summary>Отчёт игры в виде отчёта DualShock 4 (его понимает ядро) или null.</summary>
    protected abstract byte[] ToDualShock4(byte[] data);

    /// <summary>Вибрация и подсветка от игры.</summary>
    public event Action<byte[]> OutputReceived;

    /// <summary>Новое состояние от ядра, вместе с номером отчёта.</summary>
    public virtual void Show(byte[] report) => Send(report);

    protected byte[] Hid => [0x09, 0x21, 0x11, 0x01, 0x00, 0x01, 0x22, (byte)ReportDescriptor.Length, (byte)(ReportDescriptor.Length >> 8)];

    protected override byte[] InterfaceDescriptor(int type) => type switch { 0x22 => ReportDescriptor, 0x21 => Hid, _ => null };

    protected override int ClassRequest(byte request, ushort value, byte[] data, out byte[] answer)
    {
        const int input = 1, output = 2, feature = 3;
        int kind = value >> 8;
        answer = [];
        switch (request)
        {
            case 0x01: // прочитать отчёт
                answer = kind switch { input => Input, feature => Feature(value & 0xFF), _ => null };
                if (answer is not null) return 0;
                answer = [];
                return Stall;
            case 0x09: // записать отчёт
                if (kind == output) Output(OutputEndpoint, data);
                return 0;
            case 0x02: answer = [0]; return 0;
            case 0x03: answer = [1]; return 0;
            case 0x0A or 0x0B: return 0;
            default: return Stall;
        }
    }

    public override void Output(int endpoint, byte[] data)
    {
        if (endpoint == OutputEndpoint && ToDualShock4(data) is { } report) OutputReceived?.Invoke(report);
    }
}

/// <summary>Общее у проводных DualShock 4 и DualSense: свой адрес и калибровка.</summary>
internal abstract class PlayStationUsb(int place) : HidPadUsb
{
    protected override int InputEndpoint => 4;
    protected override int OutputEndpoint => 3;

    // У каждого контроллера свой адрес: по нему Steam и игры отличают их друг от друга.
    protected byte[] Address => [(byte)place, 0x57, 0x34, 0x53, 0x44, 0x02];

    // Ядро отдаёт уже поправленные показания: 16 единиц на градус в секунду и 8192 на g. Калибровка описывает ровно это.
    protected static byte[] Calibration
    {
        get
        {
            const short range = 540, turn = range * 16, g = 8192;
            short[] values = [0, 0, 0, turn, -turn, turn, -turn, turn, -turn, range, range, g, -g, g, -g, g, -g, 0];
            return [.. values.SelectMany(BitConverter.GetBytes)];
        }
    }
}
