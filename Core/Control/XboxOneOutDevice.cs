using Nefarius.ViGEm.Client.Targets;

namespace DS4Windows
{
    /// <summary>Virtual Xbox Series controller: an Xbox 360 report plus the Share button.</summary>
    public class XboxOneOutDevice : Xbox360OutDevice
    {
        public const ushort SHARE = 0x0800; // not used by the Xbox 360 report

        public XboxOneOutDevice(IXbox360Controller controller) : base(controller)
        {
        }

        public override string GetDeviceType() => "Xbox One";

        protected override ushort ExtraButtons(DS4State state) => state.Capture ? SHARE : (ushort)0;
    }
}
