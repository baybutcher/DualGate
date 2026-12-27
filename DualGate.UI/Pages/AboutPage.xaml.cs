using DualGate.Services;
using Microsoft.UI.Xaml.Controls;

namespace DualGate.Pages;

public sealed partial class AboutPage : Page
{
    public AboutPage()
    {
        InitializeComponent();
        VersionText.Text = Loc.Format("Ui.AboutBuild", typeof(App).Assembly.GetName().Version.ToString(3));
        SourceLink.Content = $"{Loc.Get("Ui.AboutSource")} DualGate";
        Links.ItemsSource = new List<LinkItem>
        {
            new("DS4Windows", "https://github.com/schmaldeo/DS4Windows"),
            new("schmaldeo", "https://github.com/schmaldeo"),
            new("Ryochan7", "https://github.com/Ryochan7"),
            new("Jays2Kings", "https://github.com/Jays2Kings/"),
            new("InhexSTER", "https://code.google.com/p/ds4-tool/"),
            new("electrobrains", "https://code.google.com/r/brianfundakowskifeldman-ds4windows/"),
            new("Contributors", "https://github.com/schmaldeo/DS4Windows/blob/master/contributors.txt"),
            new("hbashton", "https://github.com/hbashton/DS4Windows"),
            new("ViGEmBus", "https://github.com/nefarius/ViGEmBus"),
            new("usbip-win2", "https://github.com/vadimgrn/usbip-win2"),
            new("HidHide", "https://github.com/nefarius/HidHide/"),
            new("FakerInput", "https://github.com/Ryochan7/FakerInput/"),
            new("CRC32", "https://github.com/dariogriffo/Crc32"),
            new("1€ Filter", "http://cristal.univ-lille.fr/~casiez/1euro/"),
            new("dualsense-tester", "https://github.com/daidr/dualsense-tester"),
            new("ZerkSense5", "https://github.com/florinp93/ZerkSense5"),
            new("VIIPER", "https://github.com/Alia5/VIIPER"),
            new("GP2040-CE", "https://github.com/OpenStickCommunity/GP2040-CE"),
            new("Fluent UI System Icons", "https://github.com/microsoft/fluentui-system-icons"),
            new("vJoyInterfaceCS", "https://github.com/shauleiz/vJoy/tree/master/apps/common/vJoyInterfaceCS"),
        };
    }
}

[Microsoft.UI.Xaml.Data.Bindable]
public sealed partial class LinkItem(string title, string uri)
{
    public string Title { get; } = title;
    public Uri Uri { get; } = new(uri);
}
