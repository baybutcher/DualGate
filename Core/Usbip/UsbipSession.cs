using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;

namespace DS4Windows.Usbip;

/// <summary>Разговор драйвера usbip-win2 с одним подключённым устройством. По мотивам ZerkSense5 (MIT).</summary>
internal sealed class UsbipSession(NetworkStream stream, UsbDevice device)
{
    private const int HeaderSize = 48;
    private const int Unlinked = -104; // ECONNRESET: запрос отменён
    private const uint Submit = 1, Unlink = 2, SubmitReply = 3, UnlinkReply = 4;

    private readonly record struct Request(uint Number, int Length);

    private readonly object sendLock = new(), inputLock = new();
    // Windows заранее присылает запросы «дай следующее состояние», ответ на них — новый отчёт.
    private readonly Dictionary<int, Queue<Request>> waiting = [];
    private readonly Dictionary<int, byte[]> fresh = [];
    // Ответы на команды: их, в отличие от состояния, нельзя ни пропустить, ни переставить.
    private readonly Dictionary<int, LinkedList<byte[]>> answers = [];
    // Звуковые пакеты, на которые ещё рано отвечать.
    private readonly HashSet<uint> sounds = [];
    private readonly SoundPacer pacer = new();
    private byte[] replyBuffer = new byte[HeaderSize + 64]; // под sendLock: ответов сотни в секунду

    /// <summary>Работает, пока устройство подключено.</summary>
    public void Run()
    {
        using (pacer) Listen();
    }

    private void Listen()
    {
        var header = new byte[HeaderSize];
        while (true)
        {
            stream.ReadExactly(header);
            switch (Read(header, 0))
            {
                case Submit: OnSubmit(header); break;
                case Unlink: OnUnlink(Read(header, 4), Read(header, 20)); break;
                default: return;
            }
        }
    }

    private void OnSubmit(byte[] header)
    {
        uint number = Read(header, 4);
        bool toHost = Read(header, 12) == 1;
        int endpoint = (int)Read(header, 16), length = (int)Read(header, 24);
        if (length is < 0 or > 0x100000) throw new IOException("USB/IP: bad length");

        byte[] data = [];
        if (!toHost && length > 0) stream.ReadExactly(data = new byte[length]);

        if (device.Sound is not null && DualSenseSound.Has(endpoint))
        {
            OnSound(number, endpoint, toHost, (int)Read(header, 32), data);
        }
        else if (endpoint == 0)
        {
            int status = device.Control(header[40..48], data, out byte[] answer);
            if (answer.Length > length) answer = answer[..length];
            Reply(number, status, toHost ? answer : [], toHost ? answer.Length : status == 0 ? length : 0);
        }
        else if (!toHost)
        {
            // Сначала ответ: обработчик вибрации не должен задерживать Windows.
            Reply(number, 0, [], length);
            device.Output(endpoint, data);
        }
        else
        {
            byte[] ready;
            lock (inputLock)
            {
                if (!TakeAnswer(endpoint, length, out ready) && !fresh.Remove(endpoint, out ready))
                {
                    if (!waiting.TryGetValue(endpoint, out var queue)) waiting[endpoint] = queue = [];
                    queue.Enqueue(new Request(number, length));
                }
            }
            if (ready is not null) ReplyInput(new Request(number, length), ready);
        }
    }

    private void OnSound(uint number, int endpoint, bool toHost, int count, byte[] data)
    {
        const int describedSize = 16;
        if (count is < 1 or > 1024) throw new IOException("USB/IP: bad sound packet count");
        var packets = new byte[count * describedSize]; // у каждого: смещение, длина, сколько передано, ошибка
        stream.ReadExactly(packets);
        lock (sounds) sounds.Add(number);
        pacer.Add(endpoint, count, () =>
        {
            // Могли отменить.
            lock (sounds)
                if (!sounds.Remove(number)) return;
            int total = 0;
            for (int i = 0; i < packets.Length; i += describedSize)
            {
                int offset = (int)Read(packets, i), length = (int)Read(packets, i + 4);
                if (toHost) length = Math.Min(length, DualSenseSound.PacketSize(endpoint));
                else if (offset >= 0 && length >= 0 && (long)offset + length <= data.Length) device.Sound.Play(data.AsSpan(offset, length));
                Write(packets, i + 8, (uint)length);
                Write(packets, i + 12, 0);
                total += length;
            }
            var reply = new byte[HeaderSize + (toHost ? total : 0) + packets.Length]; // микрофон молчит
            Write(reply, 0, SubmitReply);
            Write(reply, 4, number);
            Write(reply, 24, (uint)total);
            Write(reply, 28, SoundPacer.Frame);
            Write(reply, 32, (uint)count);
            packets.CopyTo(reply, reply.Length - packets.Length);
            Send(reply);
        });
    }

    private void OnUnlink(uint number, uint victim)
    {
        bool found;
        lock (sounds) found = sounds.Remove(victim);
        lock (inputLock)
        {
            foreach (var queue in waiting.Values)
            {
                for (int left = queue.Count; left > 0; left--)
                {
                    var request = queue.Dequeue();
                    if (request.Number == victim) found = true;
                    else queue.Enqueue(request);
                }
            }
        }
        var reply = new byte[HeaderSize];
        Write(reply, 0, UnlinkReply);
        Write(reply, 4, number);
        Write(reply, 20, unchecked((uint)(found ? Unlinked : 0)));
        Send(reply);
    }

    /// <summary>Новое состояние. Если Windows его ещё не ждёт, отдадим при следующем запросе — самое свежее.</summary>
    public void PushInput(int endpoint, byte[] report)
    {
        Request request;
        lock (inputLock)
        {
            if (!waiting.TryGetValue(endpoint, out var queue) || !queue.TryDequeue(out request))
            {
                fresh[endpoint] = report;
                return;
            }
        }
        ReplyInput(request, report);
    }

    /// <summary>Ответ на команду. Дойдёт целиком и раньше ещё не отданного состояния.</summary>
    public void PushAnswer(int endpoint, byte[] data)
    {
        Request request;
        lock (inputLock)
        {
            if (!answers.TryGetValue(endpoint, out var list)) answers[endpoint] = list = [];
            list.AddLast(data);
            if (!waiting.TryGetValue(endpoint, out var queue) || !queue.TryDequeue(out request)) return;
            TakeAnswer(endpoint, request.Length, out data);
        }
        ReplyInput(request, data);
    }

    private bool TakeAnswer(int endpoint, int length, out byte[] data)
    {
        data = null;
        if (!answers.TryGetValue(endpoint, out var list) || list.First is null) return false;
        data = list.First.Value;
        list.RemoveFirst();
        if (data.Length > length)
        {
            list.AddFirst(data[length..]);
            data = data[..length];
        }
        return true;
    }

    private void ReplyInput(Request request, byte[] report)
    {
        int length = Math.Min(report.Length, request.Length);
        Reply(request.Number, 0, report.AsSpan(0, length), length);
    }

    private void Reply(uint number, int status, ReadOnlySpan<byte> data, int actual)
    {
        lock (sendLock)
        {
            int size = HeaderSize + data.Length;
            if (replyBuffer.Length < size) replyBuffer = new byte[size];
            var reply = replyBuffer;
            Array.Clear(reply, 0, HeaderSize);
            Write(reply, 0, SubmitReply);
            Write(reply, 4, number);
            Write(reply, 20, unchecked((uint)status));
            Write(reply, 24, (uint)actual);
            Write(reply, 32, uint.MaxValue); // не изохронный
            data.CopyTo(reply.AsSpan(HeaderSize));
            Send(reply.AsSpan(0, size));
        }
    }

    private void Send(ReadOnlySpan<byte> data)
    {
        try
        {
            lock (sendLock) stream.Write(data);
        }
        // Устройство отключили: цикл чтения заметит это сам.
        catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }
    }

    private static uint Read(byte[] data, int offset) => BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset));
    private static void Write(byte[] data, int offset, uint value) => BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(offset), value);
}
