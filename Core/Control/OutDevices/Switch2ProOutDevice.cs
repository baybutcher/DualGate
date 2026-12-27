using Nefarius.ViGEm.Client.Targets;

namespace DS4Windows
{
    /// <summary>
    /// Virtual Switch 2 Pro controller. The device itself converts the DS4 report. Buttons that a DS4
    /// does not have travel in the unused end of the report.
    /// </summary>
    class Switch2ProOutDevice : DS4OutDeviceExt
    {
        public const int EXTRA_BUTTONS = 62;
        public const byte CAPTURE = 0x01, GL = 0x02, GR = 0x04, C = 0x08;

        public Switch2ProOutDevice(IDualShock4Controller controller) : base(controller)
        {
        }

        public override string GetDeviceType() => "Switch 2 Pro";

        protected override void SubmitReport(DS4State state)
        {
            byte extra = 0;
            if (state != null)
            {
                if (state.Capture) extra |= CAPTURE;
                if (state.BLP || state.FnL || state.SideL) extra |= GL;
                if (state.BRP || state.FnR || state.SideR) extra |= GR;
                if (state.Mute) extra |= C;
            }
            rawOutReportEx[EXTRA_BUTTONS] = extra;
            base.SubmitReport(state);
        }
    }
}
