using System;
using Nefarius.ViGEm.Client.Targets;

namespace DS4Windows
{
    /// <summary>
    /// Virtual DualSense and DualSense Edge. Everything the DS4 report already contains
    /// (sticks, buttons, motion, touch) is taken from it and moved to the DualSense layout.
    /// </summary>
    class DualSenseOutDevice : DS4OutDeviceExt
    {
        private const int REPORT_SIZE = 63; // without report id
        private const byte USB_POWER_AND_DATA = 0x18;

        private readonly byte[] report = new byte[REPORT_SIZE];
        private readonly bool edge;
        private byte sequence;

        public DualSenseOutDevice(IDualShock4Controller controller, bool edge) : base(controller)
        {
            this.edge = edge;
        }

        public override string GetDeviceType() => edge ? "DualSense Edge" : "DualSense";

        protected override void SubmitReport(DS4State state)
        {
            byte[] ds4 = rawOutReportEx;
            Array.Copy(ds4, 0, report, 0, 4);     // sticks
            report[4] = ds4[7];                   // L2
            report[5] = ds4[8];                   // R2
            report[6] = sequence++;
            report[7] = ds4[4];                   // d-pad and face buttons
            report[8] = ds4[5];                   // L1..R3
            report[9] = (byte)(ds4[6] & 0x03);    // PS, touchpad click
            uint timestamp = 0;
            byte battery = 10;
            if (state != null)
            {
                if (state.Mute) report[9] |= 0x04;
                if (edge)
                {
                    if (state.FnL) report[9] |= 0x10;
                    if (state.FnR) report[9] |= 0x20;
                    if (state.BLP) report[9] |= 0x40;
                    if (state.BRP) report[9] |= 0x80;
                }
                timestamp = unchecked((uint)(state.totalMicroSec * 3)); // 1/3 us units
                battery = (byte)Math.Min(state.Battery / 10, 10);
            }
            Array.Copy(ds4, 12, report, 15, 12);  // gyro and accelerometer
            BitConverter.TryWriteBytes(report.AsSpan(27), timestamp);
            Array.Copy(ds4, 34, report, 32, 8);   // two fingers
            report[40] = ds4[33];                 // touch packet counter
            report[52] = battery;
            report[53] = USB_POWER_AND_DATA;
            cont.SubmitRawReport(report);
        }

        public override void ResetState(bool submit = true)
        {
            base.ResetState(false);
            rawOutReportEx[34] = rawOutReportEx[38] = 0x80; // no fingers on the touchpad
            if (submit) SubmitReport(null);
        }
    }
}
