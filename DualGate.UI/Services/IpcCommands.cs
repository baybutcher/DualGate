using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;
using DS4Windows;
using DS4WinWPF.DS4Forms.ViewModels;

namespace DualGate.Services;

/// <summary>
/// Управление работающей программой из командной строки: <c>-command LoadProfile.1.Имя</c> и т. п.
/// Протокол тот же, что у прежней версии: имя класса окна в общей памяти и WM_COPYDATA.
/// </summary>
internal static class IpcCommands
{
    // Имена остались от DS4Windows: по ним программу находят готовые скрипты и DS4WindowsCmd.
    public const string WindowTitle = "DS4Windows";
    private const string ClassNameMap = "DS4Windows_IPCClassName.dat";
    private const string ResultMap = "DS4Windows_IPCResultData.dat";
    private const string ResultEvent = "DS4Windows_IPCResultData_ReadyEvent";
    private const string ResultMutex = "DS4Windows_IPCResultData_SingleTaskMtx";
    private const uint WM_COPYDATA = 0x004A;
    private const int ResultSize = 256;

    private static MemoryMappedFile classNameMap;

    /// <summary>Сообщает клиентам, какому окну слать команды.</summary>
    public static void Publish(string windowClass)
    {
        try
        {
            byte[] name = Encoding.ASCII.GetBytes(windowClass);
            classNameMap = MemoryMappedFile.CreateNew(ClassNameMap, 128);
            using var view = classNameMap.CreateViewAccessor(0, name.Length);
            view.WriteArray(0, name, 0, name.Length);
        }
        catch (IOException) { } // не критично: просто не будет управления из командной строки
    }

    public static void Unpublish() => classNameMap?.Dispose();

    // ---- Клиент ----

    public static void Send(string command)
    {
        IntPtr window = FindWindowW(ReadClassName(), WindowTitle);
        if (window == IntPtr.Zero) return;

        bool isQuery = command.StartsWith("query.", StringComparison.OrdinalIgnoreCase);
        if (!isQuery)
        {
            SendText(window, command);
            return;
        }

        // Запрос возвращает строку через общую память; мьютекс не даёт двум клиентам её перемешать.
        using var mutex = new Mutex(false, ResultMutex);
        bool owned;
        try
        {
            owned = mutex.WaitOne(10000);
        }
        catch (AbandonedMutexException)
        {
            owned = true;
        }
        if (!owned) return;

        try
        {
            using var map = MemoryMappedFile.CreateNew(ResultMap, ResultSize);
            using var ready = new EventWaitHandle(false, EventResetMode.AutoReset, ResultEvent);
            SendText(window, command);
            if (ready.WaitOne(10000))
            {
                byte[] buffer = new byte[ResultSize];
                using var view = map.CreateViewAccessor(0, ResultSize);
                view.ReadArray(0, buffer, 0, buffer.Length);
                Print(Encoding.UTF8.GetString(buffer).TrimEnd('\0'));
            }
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }

    private static void Print(string text)
    {
        AttachConsole(uint.MaxValue); // программа оконная, своей консоли нет
        Console.WriteLine(text);
    }

    private static string ReadClassName()
    {
        try
        {
            byte[] buffer = new byte[128];
            using var map = MemoryMappedFile.OpenExisting(ClassNameMap);
            using var view = map.CreateViewAccessor(0, buffer.Length);
            view.ReadArray(0, buffer, 0, buffer.Length);
            return Encoding.ASCII.GetString(buffer).TrimEnd('\0');
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static void SendText(IntPtr window, string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        IntPtr memory = Marshal.AllocHGlobal(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, memory, bytes.Length);
            var data = new COPYDATASTRUCT { cbData = bytes.Length, lpData = memory };
            SendMessageW(window, WM_COPYDATA, IntPtr.Zero, ref data);
        }
        finally
        {
            Marshal.FreeHGlobal(memory);
        }
    }

    // ---- Сервер ----

    public static void Handle(IntPtr lParam, Host host, ControllerListViewModel list)
    {
        var data = Marshal.PtrToStructure<COPYDATASTRUCT>(lParam);
        if (data.cbData is < 4 or > 256) return;
        byte[] bytes = new byte[data.cbData];
        Marshal.Copy(data.lpData, bytes, 0, bytes.Length);

        try
        {
            Execute(Encoding.UTF8.GetString(bytes).Split('.'), host, list);
        }
        catch (Exception ex)
        {
            Log.Add(ex.Message, warning: true); // ошибка в чужой команде не должна ронять программу
        }
    }

    private static void Execute(string[] args, Host host, ControllerListViewModel list)
    {
        string command = args[0].ToLowerInvariant();
        int slot = args.Length > 1 && int.TryParse(args[1], out int number) ? number - 1 : -1;
        bool validSlot = slot is >= 0 and < ControlService.MAX_DS4_CONTROLLER_COUNT;
        list.ControllerDict.TryGetValue(slot, out CompositeDeviceModel controller);

        switch (command)
        {
            case "start": _ = host.SetServiceAsync(true); break;
            case "stop": _ = host.SetServiceAsync(false); break;
            case "cycle": _ = host.ToggleServiceAsync(); break;
            case "shutdown": host.RequestExit(); break;

            case "disconnect" when args.Length == 1:
                foreach (var item in list.ControllerDict.Values.ToArray()) item.RequestDisconnect();
                break;
            case "disconnect":
                controller?.RequestDisconnect();
                break;

            case "changeledcolor" when args.Length >= 5 && controller is not null:
                byte.TryParse(args[2], out byte red);
                byte.TryParse(args[3], out byte green);
                byte.TryParse(args[4], out byte blue);
                controller.UpdateCustomLightColor(Windows.UI.Color.FromArgb(255, red, green, blue));
                break;

            case "loadprofile" or "loadtempprofile" when args.Length >= 3 && validSlot:
                // В имени профиля могут быть точки.
                LoadProfile(slot, string.Join('.', args[2..]), temporary: command == "loadtempprofile", controller);
                break;

            case "outputslot" when args.Length >= 3 && validSlot:
                var output = Host.Hub.OutputslotMan.OutputSlots[slot];
                switch (args[2].ToLowerInvariant())
                {
                    case "unplug": Host.Hub.DetachUnboundOutDev(output); break;
                    case "plugds4": Host.Hub.AttachUnboundOutDev(output, OutContType.DS4); break;
                    case "plugx360": Host.Hub.AttachUnboundOutDev(output, OutContType.X360); break;
                    case "plugdualsense": Host.Hub.AttachUnboundOutDev(output, OutContType.DualSense); break;
                    case "plugdualsenseedge": Host.Hub.AttachUnboundOutDev(output, OutContType.DualSenseEdge); break;
                    case "plugxboxone": Host.Hub.AttachUnboundOutDev(output, OutContType.XboxOne); break;
                    case "plugswitch2pro": Host.Hub.AttachUnboundOutDev(output, OutContType.Switch2Pro); break;
                }
                break;

            case "query" when args.Length >= 3:
                WriteResult(validSlot ? Query(args[2].ToLowerInvariant(), slot) : "");
                break;
        }
    }

    private static void LoadProfile(int slot, string name, bool temporary, CompositeDeviceModel controller)
    {
        if (!File.Exists(Path.Combine(Global.appdatapath, "Profiles", name + ".xml"))) return;

        if (temporary)
        {
            if (controller is null) return;
            Task.Run(() => controller.Device.HaltReportingRunAction(
                () => Global.LoadTempProfile(slot, name, true, Host.Hub))).Wait();
            Host.Hub.LogDebug(string.Format(DS4WinWPF.Properties.Resources.UsingProfile, slot + 1, name, controller.Device.Battery));
        }
        else if (controller is not null) controller.ChangeSelectedProfile(name);
        else Global.ProfilePath[slot] = name; // применится, когда контроллер подключат
    }

    private static string Query(string property, int slot)
    {
        var device = Host.Hub.DS4Controllers[slot];
        var output = Host.Hub.OutputslotMan.OutputSlots[slot];
        return property switch
        {
            "profilename" => Global.useTempProfile[slot] ? Global.tempprofilename[slot] : Global.ProfilePath[slot],
            "outconttype" => Global.OutContType[slot].ToString(),
            "activeoutdevtype" => Global.activeOutDevType[slot].ToString(),
            "usedinputonly" => Global.useDInputOnly[slot].ToString(),
            "devicevidpid" => device is null ? "" : $"VID={device.HidDevice.Attributes.VendorHexId}, PID={device.HidDevice.Attributes.ProductHexId}",
            "devicepath" => device?.HidDevice.DevicePath,
            "macaddress" => device?.MacAddress,
            "displayname" => device?.DisplayName,
            "conntype" => device?.ConnectionType.ToString(),
            "exclusivestatus" => device?.CurrentExclusiveStatus.ToString(),
            "battery" => device?.Battery.ToString(),
            "charging" => device?.Charging.ToString(),
            "outputslottype" => output.CurrentType.ToString(),
            "outputslotpermanenttype" => output.PermanentType.ToString(),
            "outputslotattachedstatus" => output.CurrentAttachedStatus.ToString(),
            "outputslotinputbound" => output.CurrentInputBound.ToString(),
            "apprunning" => Host.Hub.running.ToString(),
            _ => "",
        } ?? "";
    }

    private static void WriteResult(string text)
    {
        try
        {
            using var ready = EventWaitHandle.OpenExisting(ResultEvent);
            using var map = MemoryMappedFile.OpenExisting(ResultMap);
            using var view = map.CreateViewAccessor(0, ResultSize);
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            view.WriteArray(0, bytes, 0, Math.Min(bytes.Length, ResultSize));
            ready.Set();
        }
        catch (Exception ex) when (ex is IOException or WaitHandleCannotBeOpenedException) { }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct COPYDATASTRUCT
    {
        public IntPtr dwData;
        public int cbData;
        public IntPtr lpData;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowW(string className, string title);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessageW(IntPtr hWnd, uint msg, IntPtr wParam, ref COPYDATASTRUCT data);

    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(uint processId);
}