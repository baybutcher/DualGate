using System;
using System.Linq;

namespace DS4Windows
{
    /// <summary>
    /// Trigger effects of DSX mods. Presets are from ZerkSense5 (MIT), modes 20-26 and the custom ones
    /// from hbashton/DS4Windows (GPL-3).
    /// </summary>
    public static class DsxEffect
    {
        private static readonly byte[] CustomModes = [0x00, 0x01, 0x21, 0x05, 0x25, 0x02, 0x22, 0x06, 0x26, 0x06, 0x26, 0x06, 0x26, 0x06, 0x26, 0x06, 0x26];

        /// <returns>null if the mode is not known. Values out of range are moved into it.</returns>
        public static byte[] Encode(int mode, int[] values)
        {
            int At(int i, int fallback = 0) => i < values.Length ? values[i] : fallback;
            byte[] Hold(int start, int strength) => strength <= 0 ? TriggerBlock.Off() : TriggerBlock.Resistance(TriggerBlock.Flat(start, strength));
            byte[] Shake(int start, int strength, int frequency) =>
                strength <= 0 || frequency <= 0 ? TriggerBlock.Off() : TriggerBlock.Vibration(start, strength, frequency);

            switch (mode)
            {
                case 0 or 20: return TriggerBlock.Off();
                case 1: return Raw(0x02, 144, 160, 255); // GameCube
                case 2: return Hold(0, 1); // very soft
                case 3: return Hold(0, 3); // soft
                case 4: return Hold(0, 6); // hard
                case 5: return Hold(0, 7); // very hard
                case 6 or 7: return Hold(0, 8); // hardest, rigid
                case 8: return Shake(0, 8, Math.Max(At(0, 10), 1));
                case 9: return TriggerBlock.Resistance([8, 0, 8, 0, 8, 0, 8, 0, 8, 0]); // choppy
                case 10: return Hold(0, 4); // medium
                case 11: return Shake(0, 4, 10);
                case 12:
                    int kind = At(0);
                    if (kind < 0 || kind >= CustomModes.Length) return null;
                    byte[] custom = Raw(CustomModes[kind], [.. Enumerable.Range(1, 6).Select(i => At(i))]);
                    custom[9] = ToByte(At(7));
                    return custom;
                case 13 or 21: return Hold(At(0), At(1));
                case 14: return At(2) <= 0 || At(3) <= 0 ? TriggerBlock.Off() : TriggerBlock.Bow(At(0), At(1), At(2), At(3));
                case 15: return Rhythm(0x23, At(0), At(1), At(3) & 7 | (At(2) & 7) << 3, At(4), 0); // gallop
                case 16 or 22: return At(2) <= 0 ? TriggerBlock.Off() : TriggerBlock.Weapon(At(0), At(1), At(2));
                case 17 or 23: return Shake(At(0), At(1), At(2));
                case 18: return Rhythm(0x27, At(0), At(1), At(2) & 7 | (At(3) & 7) << 3, At(4), At(5)); // machine gun
                case 24: return Slope(At(0), At(1), At(2), At(3));
                case 25: return TriggerBlock.Resistance([.. Enumerable.Range(0, TriggerBlock.ZoneCount).Select(i => Math.Clamp(At(i), 0, TriggerBlock.MaxStrength))]);
                case 26:
                    if (At(0) <= 0) return TriggerBlock.Off();
                    byte[] zones = TriggerBlock.Resistance([.. Enumerable.Range(1, TriggerBlock.ZoneCount).Select(i => Math.Clamp(At(i), 0, TriggerBlock.MaxStrength))]);
                    zones[0] = 0x26;
                    zones[9] = ToByte(At(0));
                    return zones;
                default: return null;
            }
        }

        private static byte[] Slope(int start, int end, int from, int to)
        {
            start = Math.Clamp(start, 0, 8);
            end = Math.Clamp(end, start + 1, 9);
            (from, to) = (Math.Clamp(from, 1, TriggerBlock.MaxStrength), Math.Clamp(to, 1, TriggerBlock.MaxStrength));
            return TriggerBlock.Resistance([.. Enumerable.Range(0, TriggerBlock.ZoneCount).Select(i =>
                i < start ? 0 : i >= end ? to : (int)Math.Round(from + (double)(to - from) * (i - start) / (end - start)))]);
        }

        private static byte[] Rhythm(byte mode, int start, int end, int feet, int frequency, int period)
        {
            if (frequency <= 0) return TriggerBlock.Off();
            start = Math.Clamp(start, 0, 8);
            int zones = 1 << start | 1 << Math.Clamp(end, start + 1, 9);
            return Raw(mode, zones & 0xFF, zones >> 8, feet, frequency, period);
        }

        private static byte[] Raw(byte mode, params int[] values)
        {
            var block = new byte[TriggerBlock.Size];
            block[0] = mode;
            for (int i = 0; i < values.Length; i++) block[i + 1] = ToByte(values[i]);
            return block;
        }

        private static byte ToByte(int value) => (byte)Math.Clamp(value, 0, 255);
    }
}
