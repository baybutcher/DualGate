using System;
using System.Linq;

namespace DS4Windows
{
    public enum TriggerKind { None, Resistance, Weapon, Bow, Gallop, Vibration, MachineGun, Other }

    /// <summary>
    /// Adaptive trigger effect as the DualSense takes it: 11 bytes, the first one is the mode.
    /// The travel is split into 10 zones, strength is 1-8. Based on ZerkSense5 (MIT).
    /// </summary>
    public static class TriggerBlock
    {
        public const int Size = 11, ZoneCount = 10, MaxStrength = 8;
        private const byte ModeOff = 0x05, ModeResistance = 0x21, ModeBow = 0x22, ModeWeapon = 0x25, ModeVibration = 0x26;

        public static byte[] Off()
        {
            var block = new byte[Size];
            block[0] = ModeOff;
            return block;
        }

        public static byte[] Resistance(int[] zones) => Zones(ModeResistance, zones);

        public static byte[] Vibration(int start, int strength, int frequency)
        {
            byte[] block = Zones(ModeVibration, Flat(start, strength));
            block[9] = (byte)Math.Clamp(frequency, 1, 255);
            return block;
        }

        public static byte[] Weapon(int start, int end, int strength)
        {
            start = Math.Clamp(start, 2, 7);
            byte[] block = Edges(ModeWeapon, start, Math.Clamp(end, start + 1, 8));
            block[3] = (byte)(Math.Clamp(strength, 1, MaxStrength) - 1);
            return block;
        }

        public static byte[] Bow(int start, int end, int strength, int snap)
        {
            start = Math.Clamp(start, 0, 7);
            byte[] block = Edges(ModeBow, start, Math.Clamp(end, start + 1, 8));
            block[3] = (byte)((Math.Clamp(strength, 1, MaxStrength) - 1) | ((Math.Clamp(snap, 1, MaxStrength) - 1) << 3));
            return block;
        }

        /// <summary>The same strength from the given zone to the end of the travel.</summary>
        public static int[] Flat(int start, int strength) =>
            Enumerable.Range(0, ZoneCount).Select(i => i >= Math.Clamp(start, 0, 9) ? Math.Clamp(strength, 1, MaxStrength) : 0).ToArray();

        public static TriggerKind KindOf(byte[] block) => block is null ? TriggerKind.None : block[0] switch
        {
            0x00 or ModeOff => TriggerKind.None,
            ModeResistance or 0x01 => TriggerKind.Resistance,
            ModeWeapon or 0x02 => TriggerKind.Weapon,
            ModeBow => TriggerKind.Bow,
            0x23 => TriggerKind.Gallop,
            ModeVibration or 0x06 => TriggerKind.Vibration,
            0x27 => TriggerKind.MachineGun,
            _ => TriggerKind.Other,
        };

        /// <summary>The trigger shakes instead of just holding.</summary>
        public static bool Shakes(byte[] block) => KindOf(block) is TriggerKind.Vibration or TriggerKind.MachineGun or TriggerKind.Gallop;

        /// <summary>Where a bow snaps back and how strong, 1-8. Strength 0 means there is no snap.</summary>
        public static (int Zone, int Strength) Snap(byte[] block)
        {
            if (KindOf(block) != TriggerKind.Bow) return default;
            int active = block[1] | block[2] << 8;
            for (int i = ZoneCount - 1; i >= 0; i--)
                if ((active & (1 << i)) != 0) return (i, ((block[3] >> 3) & 7) + 1);
            return default;
        }

        /// <summary>Strength in every zone, 0-8, for showing on screen.</summary>
        public static double[] Curve(byte[] block)
        {
            var curve = new double[ZoneCount];
            if (KindOf(block) == TriggerKind.None) return curve;
            int active = block[1] | block[2] << 8;
            if (block[0] is ModeResistance or ModeVibration)
            {
                uint values = BitConverter.ToUInt32(block, 3);
                for (int i = 0; i < ZoneCount; i++)
                    if ((active & (1 << i)) != 0) curve[i] = (int)((values >> (3 * i)) & 7) + 1;
            }
            else if (block[0] is ModeBow or ModeWeapon or 0x23 or 0x27)
            {
                var edges = Enumerable.Range(0, ZoneCount).Where(i => (active & (1 << i)) != 0).ToArray();
                if (edges.Length == 0) return curve;
                int strength = block[0] switch
                {
                    0x23 => MaxStrength / 2, // a gallop has no strength, only the time of the two beats
                    0x27 => Math.Max(block[3] & 7, (block[3] >> 3) & 7) + 1, // two kicks in turn, the stronger is shown
                    _ => (block[3] & 7) + 1,
                };
                // A weapon and a bow give way at the last zone, nothing holds the trigger there.
                int last = block[0] is ModeWeapon or ModeBow ? edges[^1] - 1 : edges[^1];
                for (int i = edges[0]; i <= last; i++)
                {
                    // A bow has one strength, the steps only show that the string is being drawn.
                    curve[i] = block[0] == ModeBow ? (double)strength * (i - edges[0] + 1) / (last - edges[0] + 1) : strength;
                }
            }
            else
            {
                // Old modes measure the travel and the strength in 0-255.
                (int start, int end, int strength) = block[0] switch
                {
                    0x01 => (block[1], 255, block[2]),
                    0x02 => (block[1], block[2], block[3]),
                    0x06 => (block[3], 255, block[1] == 0 ? 0 : block[2]),
                    _ => (0, 255, 128),
                };
                if (strength == 0 || end < start) return curve;
                for (int i = start * ZoneCount / 256; i <= end * ZoneCount / 256; i++) curve[i] = Math.Max(1, (strength * MaxStrength + 127) / 255);
            }
            return curve;
        }

        private static byte[] Edges(byte mode, int start, int end)
        {
            var block = new byte[Size];
            int zones = (1 << start) | (1 << end);
            (block[0], block[1], block[2]) = (mode, (byte)zones, (byte)(zones >> 8));
            return block;
        }

        private static byte[] Zones(byte mode, int[] strengths)
        {
            int active = 0;
            uint values = 0;
            for (int i = 0; i < ZoneCount; i++)
            {
                if (strengths[i] <= 0) continue;
                active |= 1 << i;
                values |= (uint)((strengths[i] - 1) & 7) << (3 * i);
            }
            var block = new byte[Size];
            (block[0], block[1], block[2]) = (mode, (byte)active, (byte)(active >> 8));
            BitConverter.TryWriteBytes(block.AsSpan(3), values);
            return block;
        }
    }
}
