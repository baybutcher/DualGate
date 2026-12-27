using System.Net.Http;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("DualGate")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("DualGateTests")]

namespace DS4WinWPF
{
    /// <summary>Замена класса App старого проекта: исходники обращаются к App.rootHub и App.requestClient.</summary>
    public static class App
    {
        public static DS4Windows.ControlService rootHub;
        public static HttpClient requestClient;
    }
}

// AutoProfileChecker.cs подключает это пространство имён, но ничего из него не берёт.
namespace Windows.Win32.UI.Accessibility
{
    internal static class Unused { }
}

namespace DS4WinWPF.DS4Forms
{
    /// <summary>ControlService берёт список приоритетов из класса главного окна.</summary>
    public static class MainWindow
    {
        public static readonly System.Collections.Generic.List<System.Diagnostics.ProcessPriorityClass> ProcessPriorityClasses =
        [
            System.Diagnostics.ProcessPriorityClass.Normal, System.Diagnostics.ProcessPriorityClass.AboveNormal,
            System.Diagnostics.ProcessPriorityClass.High, System.Diagnostics.ProcessPriorityClass.RealTime,
        ];
    }
}
