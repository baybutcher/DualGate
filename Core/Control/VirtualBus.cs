using System;
using Nefarius.ViGEm.Client.Targets;

namespace DS4Windows
{
    /// <summary>
    /// Alternative to ViGEmBus. The host application fills this in; when nothing is set,
    /// virtual controllers are created through ViGEmBus as before.
    /// </summary>
    public static class VirtualBus
    {
        /// <summary>Called on every service start. Returns the driver name or null to use ViGEmBus.</summary>
        public static Func<string> Open;
        public static Action Close;

        /// <summary>Xbox 360 or Xbox One.</summary>
        public static Func<OutContType, IXbox360Controller> CreateXbox;

        /// <summary>DS4 and everything that is fed with a DS4 report. The flag gives a DualSense its sound card.</summary>
        public static Func<OutContType, bool, IDualShock4Controller> CreateDualShock4;

        /// <summary>
        /// Whether controllers unknown to ViGEmBus can be created. They work next to it,
        /// so the answer does not depend on the driver in use.
        /// </summary>
        public static Func<bool> HasNewTypes;

        /// <summary>Name of the driver in use, null when it is ViGEmBus.</summary>
        public static string Name { get; private set; }

        internal static bool Start()
        {
            Name = Open?.Invoke();
            return Name != null;
        }

        internal static void Stop()
        {
            Name = null;
            Close?.Invoke();
        }
    }
}
