using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace DS4Windows.Usbip;

/// <summary>
/// Виртуальные контроллеры через драйвер usbip-win2: он подключается к нашему серверу на 127.0.0.1
/// и показывает Windows USB-устройства, описанные в программе.
/// </summary>
public static class UsbipBus
{
    private const int ToolTimeout = 10000, ConnectTimeout = 5000;
    private const ushort Version = 0x0111;
    private const ushort ListRequest = 0x8005, ListReply = 0x0005, ImportRequest = 0x8003, ImportReply = 0x0003;
    private const uint FullSpeed = 2;

    private sealed class Plug(UsbDevice device)
    {
        public UsbDevice Device => device;
        public ManualResetEventSlim Attached { get; } = new();
        public string Port;
    }

    private static readonly object Gate = new();
    private static readonly Dictionary<string, Plug> Plugs = [];
    private static TcpListener listener;

    // Спрашиваем каждый раз: драйверы ставят и удаляют при работающей программе.
    private static Func<bool> wanted, installed;

    private static string Tool => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "USBip", "usbip.exe");

    /// <param name="useUsbip">Создавать ли Xbox 360 и DS4 через usbip.</param>
    /// <param name="isInstalled">Стоит ли сам драйвер: ViGEmBus умеет только Xbox 360 и DS4.</param>
    public static void Register(Func<bool> useUsbip, Func<bool> isInstalled)
    {
        wanted = useUsbip;
        installed = isInstalled;
        VirtualBus.Open = Open;
        VirtualBus.Close = Close;
        VirtualBus.CreateXbox = type => new UsbipXbox(place => type == OutContType.XboxOne ? new XboxOneUsb(place) : new Xbox360Usb(place));
        VirtualBus.CreateDualShock4 = (type, sound) => new UsbipDualShock4(place => type switch
        {
            OutContType.DualSense or OutContType.DualSenseEdge => new DualSenseUsb(place, type == OutContType.DualSenseEdge, sound),
            OutContType.Switch2Pro => new Switch2ProUsb(place),
            _ => new DualShock4Usb(place),
        });
        VirtualBus.HasNewTypes = () => installed() && File.Exists(Tool);
    }

    private static string Open()
    {
        if (!wanted() || !File.Exists(Tool)) return null;
        try
        {
            // Программа есть, но драйвер отвечает только после перезагрузки.
            RunTool("port");
            lock (Gate) Listen();
            return "usbip-win2";
        }
        catch (Exception ex) when (ex is Win32Exception or SocketException)
        {
            AppLogger.LogToGui($"usbip-win2: {ex.Message}", true);
            return null;
        }
    }

    private static void Listen()
    {
        if (listener is not null) return;
        var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        listener = server;
        new Thread(() => Accept(server)) { IsBackground = true, Name = "USB/IP" }.Start();
    }

    private static void Close()
    {
        lock (Gate)
        {
            listener?.Stop();
            listener = null;
        }
    }

    /// <summary>Подключает устройство. Номер места постоянный: по нему Windows узнаёт знакомый контроллер.</summary>
    internal static void Connect(Func<int, UsbDevice> create, out UsbDevice device)
    {
        string id;
        Plug plug;
        int server;
        lock (Gate)
        {
            Listen(); // Xbox 360 и DS4 может создавать ViGEmBus, тогда сервер ещё не запущен
            server = ((IPEndPoint)listener.LocalEndpoint).Port;
            int place = 1;
            while (Plugs.ContainsKey($"1-{place}")) place++;
            id = $"1-{place}";
            Plugs[id] = plug = new Plug(device = create(place));
        }
        var sound = device.Sound is null ? null : DefaultSound.Remember();
        try
        {
            plug.Port = RunTool($"--tcp-port {server} attach -r 127.0.0.1 -b {id} --once --terse").Trim();
            if (!plug.Attached.Wait(ConnectTimeout)) throw new Win32Exception("usbip-win2 did not attach the controller");
            sound?.Keep();
        }
        catch (Exception ex)
        {
            AppLogger.LogToGui($"usbip-win2: {ex.Message}", true);
            Disconnect(device);
            throw;
        }
    }

    internal static void Disconnect(UsbDevice device)
    {
        string id;
        Plug plug;
        lock (Gate)
        {
            (id, plug) = Plugs.FirstOrDefault(p => p.Value.Device == device);
            if (plug is null) return;
        }
        try
        {
            if (int.TryParse(plug.Port, out int port)) RunTool($"detach -p {port}");
        }
        catch (Win32Exception ex)
        {
            AppLogger.LogToGui($"usbip-win2: {ex.Message}", true);
        }
        lock (Gate) Plugs.Remove(id);
    }

    private static string RunTool(string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(Tool, arguments)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        });
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(ToolTimeout))
        {
            process.Kill();
            throw new Win32Exception("usbip.exe timed out");
        }
        if (process.ExitCode != 0) throw new Win32Exception(process.ExitCode, $"usbip {arguments}: {(errors.Result + output.Result).Trim()}");
        return output.Result;
    }

    // ---- Сервер ----

    private static void Accept(TcpListener server)
    {
        try
        {
            while (true)
            {
                var client = server.AcceptTcpClient();
                client.NoDelay = true;
                new Thread(() => Serve(client)) { IsBackground = true, Name = "USB/IP device", Priority = ThreadPriority.AboveNormal }.Start();
            }
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException or InvalidOperationException) { } // сервер остановлен
    }

    private static void Serve(TcpClient client)
    {
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                var header = new byte[8];
                stream.ReadExactly(header);
                switch (BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(2)))
                {
                    case ListRequest: SendList(stream); break;
                    case ImportRequest: Import(stream); break;
                }
            }
            catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException) { } // устройство отключили
        }
    }

    private static void SendList(NetworkStream stream)
    {
        KeyValuePair<string, Plug>[] plugs;
        lock (Gate) plugs = [.. Plugs];
        List<byte> reply = [.. Header(ListReply, 0), 0, 0, 0, (byte)plugs.Length];
        foreach (var (id, plug) in plugs)
        {
            reply.AddRange(Describe(id, plug.Device));
            foreach (byte[] kind in plug.Device.Interfaces) reply.AddRange([.. kind, 0]);
        }
        stream.Write([.. reply]);
    }

    private static void Import(NetworkStream stream)
    {
        var name = new byte[32];
        stream.ReadExactly(name);
        string id = Encoding.ASCII.GetString(name).TrimEnd('\0');
        Plug plug;
        lock (Gate)
        {
            if (!Plugs.TryGetValue(id, out plug) || plug.Device.Session is not null)
            {
                stream.Write(Header(ImportReply, 1));
                return;
            }
            plug.Device.Session = new UsbipSession(stream, plug.Device);
        }
        try
        {
            stream.Write([.. Header(ImportReply, 0), .. Describe(id, plug.Device)]);
            plug.Attached.Set();
            plug.Device.Session.Run();
        }
        finally
        {
            plug.Device.Session = null;
        }
    }

    private static byte[] Header(ushort code, uint status)
    {
        var data = new byte[8];
        BinaryPrimitives.WriteUInt16BigEndian(data, Version);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(2), code);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(4), status);
        return data;
    }

    private static byte[] Describe(string id, UsbDevice device)
    {
        var data = new byte[312];
        Encoding.ASCII.GetBytes($"/sys/devices/ds4windows/usb1/{id}").CopyTo(data, 0);
        Encoding.ASCII.GetBytes(id).CopyTo(data, 256);
        var numbers = data.AsSpan(288);
        BinaryPrimitives.WriteUInt32BigEndian(numbers, 1);
        BinaryPrimitives.WriteUInt32BigEndian(numbers[4..], uint.Parse(id[2..]));
        BinaryPrimitives.WriteUInt32BigEndian(numbers[8..], FullSpeed);
        BinaryPrimitives.WriteUInt16BigEndian(numbers[12..], device.Vendor);
        BinaryPrimitives.WriteUInt16BigEndian(numbers[14..], device.Product);
        BinaryPrimitives.WriteUInt16BigEndian(numbers[16..], device.Release);
        numbers[21] = 1; // текущая конфигурация
        numbers[22] = 1; // всего конфигураций
        numbers[23] = (byte)device.Interfaces.Count();
        return data;
    }
}
