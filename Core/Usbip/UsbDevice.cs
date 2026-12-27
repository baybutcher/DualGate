using System;
using System.Collections.Generic;
using System.Text;

namespace DS4Windows.Usbip;

/// <summary>USB-устройство, которое существует только в программе: описание и ответы на запросы Windows.</summary>
internal abstract class UsbDevice
{
    protected const int Stall = -32; // EPIPE: «такого запроса не знаю»
    private const byte SystemRequest = 0x90;

    protected abstract byte[] DeviceDescriptor { get; }
    protected abstract byte[] ConfigDescriptor { get; }
    protected abstract string[] Strings { get; }

    /// <summary>Конечная точка, из которой Windows читает состояние геймпада.</summary>
    protected abstract int InputEndpoint { get; }

    public UsbipSession Session { get; set; }
    public byte[] Input { get; private set; }

    public ushort Vendor => BitConverter.ToUInt16(DeviceDescriptor, 8);
    public ushort Product => BitConverter.ToUInt16(DeviceDescriptor, 10);
    public ushort Release => BitConverter.ToUInt16(DeviceDescriptor, 12);

    /// <summary>Класс, подкласс и протокол каждого интерфейса.</summary>
    public IEnumerable<byte[]> Interfaces
    {
        get
        {
            var config = ConfigDescriptor;
            for (int i = 0; i < config.Length; i += config[i])
                if (config[i + 1] == 4 && config[i + 3] == 0) yield return config[(i + 5)..(i + 8)];
        }
    }

    public void Send(byte[] report)
    {
        Input = report;
        Session?.PushInput(InputEndpoint, report);
    }

    public abstract void Output(int endpoint, byte[] data);

    /// <summary>Запрос класса устройства (для HID — отчёты).</summary>
    protected virtual int ClassRequest(byte request, ushort value, byte[] data, out byte[] answer)
    {
        answer = [];
        return Stall;
    }

    /// <summary>Звук этого устройства или null.</summary>
    public virtual DualSenseSound Sound => null;

    protected virtual byte[] InterfaceDescriptor(int type) => null;

    /// <summary>Какой драйвер Windows брать для интерфейса без своего класса (описание Microsoft OS 1.0). null — не нужно.</summary>
    protected virtual (int Interface, string Driver, string InterfaceId)? SystemDriver => null;

    /// <summary>Windows выбрала конфигурацию: устройство начинает работу, в том числе заново после сброса.</summary>
    protected virtual void Configured() { }

    public int Control(byte[] setup, byte[] data, out byte[] answer)
    {
        if (Sound?.Control(setup, data, out answer) is int result) return result;
        answer = [];
        ushort value = BitConverter.ToUInt16(setup, 2);
        bool toInterface = (setup[0] & 0x1F) == 1;
        switch ((setup[0] >> 5) & 3)
        {
            case 0: break;
            case 1: return ClassRequest(setup[1], value, data, out answer);
            default:
                if (setup[1] == SystemRequest) answer = SystemDescriptor(BitConverter.ToUInt16(setup, 4)) ?? [];
                return answer.Length > 0 ? 0 : Stall;
        }
        switch (setup[1])
        {
            case 0x00: answer = [0, 0]; return 0;             // состояние
            case 0x01 or 0x03 or 0x05 or 0x0B: return 0;      // адрес, настройки
            case 0x09: Configured(); return 0;
            case 0x08: answer = [1]; return 0;
            case 0x0A: answer = [0]; return 0;
            case 0x06:
                answer = (value >> 8) switch
                {
                    0x01 => DeviceDescriptor,
                    0x02 => ConfigDescriptor,
                    0x03 => StringDescriptor(value & 0xFF),
                    int type when toInterface => InterfaceDescriptor(type),
                    _ => null,
                };
                if (answer is not null) return 0;
                answer = [];
                return Stall;
            default: return Stall;
        }
    }

    private byte[] StringDescriptor(int index)
    {
        if (index == 0) return [4, 3, 0x09, 0x04]; // английский
        if (index == 0xEE && SystemDriver is not null) return Text([.. Encoding.Unicode.GetBytes("MSFT100"), SystemRequest, 0]);
        return index <= Strings.Length ? Text(Encoding.Unicode.GetBytes(Strings[index - 1])) : null;

        static byte[] Text(byte[] text) => [(byte)(text.Length + 2), 3, .. text];
    }

    private byte[] SystemDescriptor(int index)
    {
        const int compatible = 4, properties = 5;
        if (SystemDriver is not { } driver) return null;
        byte[] body;
        switch (index)
        {
            case compatible:
                body = [1, 0, 0, 0, 0, 0, 0, 0, (byte)driver.Interface, 1, .. Encoding.ASCII.GetBytes(driver.Driver.PadRight(16, '\0')), 0, 0, 0, 0, 0, 0];
                break;
            case properties when driver.InterfaceId is null:
                body = [0, 0];
                break;
            case properties:
                byte[] name = Encoding.Unicode.GetBytes("DeviceInterfaceGUID\0"), value = Encoding.Unicode.GetBytes(driver.InterfaceId + '\0');
                body = [1, 0, .. BitConverter.GetBytes(14 + name.Length + value.Length), 1, 0, 0, 0, .. BitConverter.GetBytes((ushort)name.Length), .. name, .. BitConverter.GetBytes(value.Length), .. value];
                break;
            default: return null;
        }
        return [.. BitConverter.GetBytes(8 + body.Length), 0, 1, (byte)index, 0, .. body];
    }
}
