using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading;

namespace DS4Windows.Usbip;

/// <summary>
/// Проводной геймпад Xbox Series: с ним работает штатный драйвер Windows для Xbox One. Говорит по протоколу GIP,
/// который описан Microsoft (MS-GIPUSB). Описание устройства и порядок знакомства — VIIPER (GPL-3).
/// </summary>
internal sealed class XboxOneUsb(int place) : XboxUsb
{
    private const int Endpoint = 1, PacketSize = 64, HelloInterval = 500, StatusInterval = 20000;
    // Чаще раза в миллисекунду драйвер отчёты выбрасывает, поэтому шаг как у настоящего геймпада.
    private const int InputInterval = 4;
    private const ushort Microsoft = 0x045E, SeriesProduct = 0x0B12;
    private const ushort FirmwareMajor = 5, FirmwareMinor = 13;

    // Номера сообщений и признаки в заголовке.
    private const byte Acknowledge = 0x01, Hello = 0x02, Status = 0x03, Metadata = 0x04, Power = 0x05, Guide = 0x07, Motors = 0x09, Gamepad = 0x20;
    private const byte System = 0x20, NeedAcknowledge = 0x10, Fragment = 0x80, FirstFragment = 0x40;

    private enum Stage { Meeting, Known, Working }

    private readonly object gate = new();
    private Stage stage;
    private Timer timer, late;
    private long sent;
    private bool delayed;
    private byte systemNumber, inputNumber, guideNumber, metadataNumber;
    private bool guide;
    private byte[] last;

    protected override int InputEndpoint => Endpoint;

    // Номер по назначению Microsoft у каждого геймпада свой. По нему же Windows узнаёт знакомый.
    private ulong Id => 0x0000FFFB_44533400UL | (uint)place;

    protected override byte[] DeviceDescriptor { get; } =
    [
        0x12, 0x01, 0x00, 0x02, 0xFF, 0x47, 0xD0, 0x40,
        (byte)(Microsoft & 0xFF), Microsoft >> 8, SeriesProduct & 0xFF, SeriesProduct >> 8,
        0x13, 0x05, 0x01, 0x02, 0x03, 0x01,
    ];

    protected override byte[] ConfigDescriptor { get; } =
    [
        0x09, 0x02, 0x20, 0x00, 0x01, 0x01, 0x00, 0xA0, 0xFA,
        0x09, 0x04, 0x00, 0x00, 0x02, 0xFF, 0x47, 0xD0, 0x00,
        0x07, 0x05, 0x01, 0x03, PacketSize, 0x00, 0x04,
        0x07, 0x05, 0x81, 0x03, PacketSize, 0x00, InputInterval,
    ];

    protected override string[] Strings => ["Microsoft", "Controller", $"{Id:X16}{Id:X16}"];

    protected override (int, string, string)? SystemDriver => (0, "XGIP10", null);

    // ---- Знакомство: приветствие, рассказ о себе, команда «работай» ----

    protected override void Configured()
    {
        lock (gate)
        {
            stage = Stage.Meeting;
            last = null;
            timer ??= new Timer(_ => OnTimer());
            late ??= new Timer(_ => OnLate());
            timer.Change(0, HelloInterval);
        }
    }

    private void OnTimer()
    {
        lock (gate)
        {
            if (Session is null)
            {
                timer.Dispose();
                late.Dispose();
                timer = late = null;
            }
            // Приветствие повторяют, пока не ответят. Копить его незачем, поэтому шлём как состояние.
            else if (stage == Stage.Meeting) Send(HelloMessage());
            else if (stage == Stage.Working) SendStatus();
        }
    }

    private byte[] HelloMessage()
    {
        List<byte> data = [.. BitConverter.GetBytes(Id), .. BitConverter.GetBytes(Microsoft), .. BitConverter.GetBytes(SeriesProduct)];
        foreach (ushort part in new ushort[] { FirmwareMajor, FirmwareMinor, 3143, 0 }) data.AddRange(BitConverter.GetBytes(part));
        data.AddRange([5, 1, 1, 0, 1, 0, 1, 0]); // версия железа и трёх протоколов
        return Message(Hello, System, ref systemNumber, [.. data]);
    }

    // Заряжать нечего: питание по кабелю, батареи нет.
    private void SendStatus() => Session?.PushAnswer(Endpoint, Message(Status, System, ref systemNumber, [0x80, 0, 0, 0]));

    /// <summary>Рассказ о себе длиннее пакета: следующий кусок уходит, когда Windows подтвердит предыдущий.</summary>
    private void SendMetadata(int done)
    {
        const int header = 6, room = PacketSize - header;
        byte[] all = Description;
        int size = Math.Min(room, all.Length - done), mark = done == 0 ? all.Length : done;
        byte flags = Fragment | System;
        if (done == 0) flags |= FirstFragment;
        if (size > 0) flags |= NeedAcknowledge; // последний, пустой пакет значит «всё»
        Session?.PushAnswer(Endpoint, [Metadata, flags, metadataNumber, (byte)size, (byte)(0x80 | (mark & 0x7F)), (byte)(mark >> 7), .. all[done..(done + size)]]);
    }

    private static readonly byte[] Description = Describe();

    private static byte[] Describe()
    {
        static byte[] Words(params ushort[] words)
        {
            var bytes = new byte[words.Length * 2];
            Buffer.BlockCopy(words, 0, bytes, 0, bytes.Length);
            return bytes;
        }
        static byte[] MessageKind(byte number, ushort length, byte direction) =>
            [23, 0, number, .. Words(length, 1), direction, 0, 0, 0, .. new byte[12]];

        byte[] kind = Encoding.ASCII.GetBytes("Windows.Xbox.Input.Gamepad");
        string[] interfaces =
        [
            "9776ff56-9bfd-4581-ad45-b645bba526d6", // IController
            "082e402c-07df-45e1-a5ab-a3127af197b5", // IGamepad
            "b8f31fe7-7386-40e9-a9f8-2f21263acfb7", // INavigationController
            "7a34ce77-7de2-45c6-8ca4-0042c08bd94a", // IDevAuthPCOptOut: на компьютере подлинность не проверяют
            "ecddd2fe-d387-4294-bd96-1a712e3dc77d", // IConsoleFunctionMap: кнопка Share
        ];
        List<byte> lists =
        [
            1, .. Words(FirmwareMajor, FirmwareMinor), // с 22-го байта: прошивки
            0,                                         // 27: звук
            6, 1, 2, 3, 4, 6, 7,                       // 28: что умеет присылать
            5, 1, 4, 5, 6, 10,                         // 35: что умеет принимать
            1, .. Words((ushort)kind.Length), .. kind, // 41: вид устройства
            (byte)interfaces.Length,                   // 70
        ];
        foreach (string id in interfaces) lists.AddRange(new Guid(id).ToByteArray());
        ushort deviceSize = (ushort)(22 + lists.Count);
        byte[] messages = [2, .. MessageKind(Gamepad, 32, 0x10), .. MessageKind(Motors, 9, 0x08)];
        return
        [
            .. Words(16, 1, 0, 0, 0, 0, 0, (ushort)(16 + deviceSize + messages.Length)),
            .. Words(deviceSize, 22, 27, 28, 35, 41, 70, 0, 0, 0, 0), .. lists,
            .. messages,
        ];
    }

    // ---- Команды Windows ----

    public override void Output(int endpoint, byte[] data)
    {
        // В одном пакете может быть несколько сообщений.
        for (int start = 0; start + 4 <= data.Length;)
        {
            byte kind = data[start], flags = data[start + 1], number = data[start + 2];
            int length = data[start + 3], body = start + 4;
            if ((length & 0x80) != 0 || body + length > data.Length) return; // длинных геймпаду не шлют
            if ((flags & NeedAcknowledge) != 0)
                Session?.PushAnswer(Endpoint, [Acknowledge, System, number, 9, 0, kind, (byte)(flags & System), (byte)length, 0, 0, 0, 0, 0]);
            lock (gate) OnMessage(kind, number, data.AsSpan(body, length));
            start = body + length;
        }
    }

    private void OnMessage(byte kind, byte number, ReadOnlySpan<byte> data)
    {
        const byte start = 0, stop = 1, off = 4, quiet = 5, reset = 7;
        switch (kind)
        {
            case Metadata:
                if (stage == Stage.Meeting) stage = Stage.Known;
                metadataNumber = number;
                SendMetadata(0);
                break;
            case Acknowledge when data.Length >= 5 && data[1] == Metadata:
                SendMetadata(Math.Min(data[3] | data[4] << 8, Description.Length));
                break;
            case Power when data.Length == 1:
                switch (data[0])
                {
                    case start:
                        stage = Stage.Working;
                        timer?.Change(StatusInterval, StatusInterval);
                        SendStatus();
                        SendInput();
                        Ready.Set();
                        break;
                    case stop or off: stage = Stage.Known; break;
                    // Приходит посреди работы, похоже, при смене активного окна. Старта потом не будет, поэтому отчёты не прекращаем.
                    case quiet: OnRumble(0, 0); break;
                    case reset: Configured(); break;
                }
                break;
            // Кнопка, маска моторов, сила в процентах: курки, сильный, слабый, длительность. Нулевая длительность — стоп.
            case Motors when data.Length >= 7:
                bool stopped = data[6] == 0;
                byte Level(int motor, byte level) => stopped || motor == 0 ? (byte)0 : (byte)(Math.Min((int)level, 100) * 255 / 100);
                OnRumble(Level(data[1] & 2, data[4]), Level(data[1] & 1, data[5]));
                break;
        }
    }

    // ---- Состояние ----

    public override void Show(byte[] report)
    {
        lock (gate)
        {
            if (!report.AsSpan().SequenceEqual(last))
            {
                last = [.. report];
                delayed = true;
            }
            if (!delayed || stage != Stage.Working) return;
            if (Stopwatch.GetElapsedTime(sent).TotalMilliseconds >= InputInterval) SendInput();
            else late?.Change(InputInterval, Timeout.Infinite); // если ядро больше ничего не пришлёт
        }
    }

    private void OnLate()
    {
        lock (gate)
            if (delayed && stage == Stage.Working) SendInput();
    }

    private void SendInput()
    {
        if (last is null) return;
        delayed = false;
        sent = Stopwatch.GetTimestamp();
        ushort buttons = BitConverter.ToUInt16(last, 2);
        bool Has(int bit) => (buttons & bit) != 0;

        if (Has(0x0400) != guide)
        {
            guide = !guide;
            Session?.PushAnswer(Endpoint, Message(Guide, System, ref guideNumber, [guide ? (byte)1 : (byte)0, 0x5B]));
        }

        // Порядок кнопок у Xbox 360 и Xbox One разный.
        (int Old, int New)[] map =
        [
            (0x0010, 1 << 2), (0x0020, 1 << 3), (0x1000, 1 << 4), (0x2000, 1 << 5), (0x4000, 1 << 6), (0x8000, 1 << 7),
            (0x0001, 1 << 8), (0x0002, 1 << 9), (0x0004, 1 << 10), (0x0008, 1 << 11),
            (0x0100, 1 << 12), (0x0200, 1 << 13), (0x0040, 1 << 14), (0x0080, 1 << 15),
        ];
        int result = 0;
        foreach (var (old, its) in map) if (Has(old)) result |= its;

        var body = new byte[32];
        BitConverter.TryWriteBytes(body, (ushort)result);
        BitConverter.TryWriteBytes(body.AsSpan(2), (ushort)(last[4] * 1023 / 255)); // курки 10-битные
        BitConverter.TryWriteBytes(body.AsSpan(4), (ushort)(last[5] * 1023 / 255));
        last.AsSpan(6, 8).CopyTo(body.AsSpan(6)); // стики те же
        body[14] = Has(XboxOneOutDevice.SHARE) ? (byte)1 : (byte)0;
        Send(Message(Gamepad, 0, ref inputNumber, body));
    }

    private static byte[] Message(byte kind, byte flags, ref byte number, byte[] body)
    {
        if (++number == 0) number = 1; // нуля в нумерации нет
        return [kind, flags, number, (byte)body.Length, .. body];
    }
}
