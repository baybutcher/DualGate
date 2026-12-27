using System;

namespace DS4Windows.Usbip;

/// <summary>
/// Звуковая карта DualSense: динамик на 4 канала (1–2 — звук, 3–4 — вибрация) и микрофон, который всегда молчит.
/// Описание — ZerkSense5 (MIT).
/// </summary>
internal sealed class DualSenseSound
{
    public const int SpeakerEndpoint = 1, MicrophoneEndpoint = 2, HidInterface = 3;
    private const int Microphone = 1, MicrophonePacket = 48 * 2 * 2;
    private const byte SpeakerControl = 2, MicrophoneControl = 5;

    private readonly byte[] settings = new byte[HidInterface + 1], mute = new byte[2];
    private readonly short[] volume = [0, 48 * 256];

    public event GameSoundHandler Played;

    public static readonly byte[] Interfaces =
    [
        0x09, 0x04, 0x00, 0x00, 0x00, 0x01, 0x01, 0x00, 0x00,
        0x0A, 0x24, 0x01, 0x00, 0x01, 0x49, 0x00, 0x02, 0x01, 0x02,
        0x0C, 0x24, 0x02, 0x01, 0x01, 0x01, 0x06, 0x04, 0x33, 0x00, 0x00, 0x00,
        0x0C, 0x24, 0x06, 0x02, 0x01, 0x01, 0x03, 0x00, 0x00, 0x00, 0x00, 0x00,
        0x09, 0x24, 0x03, 0x03, 0x01, 0x03, 0x04, 0x02, 0x00,
        0x0C, 0x24, 0x02, 0x04, 0x02, 0x04, 0x03, 0x02, 0x03, 0x00, 0x00, 0x00,
        0x09, 0x24, 0x06, 0x05, 0x04, 0x01, 0x03, 0x00, 0x00,
        0x09, 0x24, 0x03, 0x06, 0x01, 0x01, 0x01, 0x05, 0x00,

        0x09, 0x04, 0x01, 0x00, 0x00, 0x01, 0x02, 0x00, 0x00,
        0x09, 0x04, 0x01, 0x01, 0x01, 0x01, 0x02, 0x00, 0x00,
        0x07, 0x24, 0x01, 0x01, 0x01, 0x01, 0x00,
        0x0B, 0x24, 0x02, 0x01, 0x04, 0x02, 0x10, 0x01, 0x80, 0xBB, 0x00,
        0x09, 0x05, 0x01, 0x09, 0x88, 0x01, 0x01, 0x00, 0x00,
        0x07, 0x25, 0x01, 0x00, 0x00, 0x00, 0x00,

        0x09, 0x04, 0x02, 0x00, 0x00, 0x01, 0x02, 0x00, 0x00,
        0x09, 0x04, 0x02, 0x01, 0x01, 0x01, 0x02, 0x00, 0x00,
        0x07, 0x24, 0x01, 0x06, 0x01, 0x01, 0x00,
        0x0B, 0x24, 0x02, 0x01, 0x02, 0x02, 0x10, 0x01, 0x80, 0xBB, 0x00,
        0x09, 0x05, 0x82, 0x05, 0xC4, 0x00, 0x01, 0x00, 0x00,
        0x07, 0x25, 0x01, 0x00, 0x00, 0x00, 0x00,
    ];

    public static bool Has(int endpoint) => endpoint is SpeakerEndpoint or MicrophoneEndpoint;

    public static int PacketSize(int endpoint) => endpoint == MicrophoneEndpoint ? MicrophonePacket : 0;

    public void Play(ReadOnlySpan<byte> packet) => Played?.Invoke(packet);

    /// <summary>Ответ на запрос к звуковой части. null — запрос не к ней.</summary>
    public int? Control(byte[] setup, byte[] data, out byte[] answer)
    {
        const int stall = -32;
        answer = [];
        byte request = setup[1];
        int kind = (setup[0] >> 5) & 3, target = setup[0] & 0x1F, number = setup[4], entity = setup[5];
        if (kind == 0 && target == 1 && number < settings.Length)
        {
            switch (request)
            {
                case 0x0A: answer = [settings[number]]; return 0;
                case 0x0B: settings[number] = setup[2]; return 0;
                default: return null;
            }
        }
        if (kind != 1) return null;
        if (target == 2) // частота звука у конечной точки
        {
            if ((setup[0] & 0x80) != 0) answer = [0x80, 0xBB, 0x00];
            return 0;
        }
        if (number != 0) return null;

        if (entity is not (SpeakerControl or MicrophoneControl)) return stall;
        int part = entity == MicrophoneControl ? Microphone : 0;
        const int muteControl = 1, volumeControl = 2;
        switch (setup[3], request)
        {
            case (muteControl, 0x01) when data.Length >= 1: mute[part] = data[0]; return 0;
            case (volumeControl, 0x01) when data.Length >= 2: volume[part] = BitConverter.ToInt16(data); return 0;
            case (muteControl, 0x81): answer = [mute[part]]; return 0;
            case (volumeControl, >= 0x81 and <= 0x84):
                answer = BitConverter.GetBytes(request switch
                {
                    0x82 => part == Microphone ? (short)0 : (short)(-100 * 256),   // наименьшая
                    0x83 => part == Microphone ? (short)(48 * 256) : (short)0,     // наибольшая
                    0x84 => part == Microphone ? (short)0x7A : (short)0x100,       // шаг
                    _ => volume[part],
                });
                return 0;
            default: return stall;
        }
    }
}
