using System;
using System.Runtime.InteropServices;
using System.Threading;
using static DS4Windows.CoreAudio;

namespace DS4Windows.Usbip;

/// <summary>
/// Windows любит делать только что появившуюся звуковую карту главной, и звук игры ушёл бы в виртуальный геймпад.
/// Возвращаем то, что было выбрано до подключения.
/// </summary>
internal sealed class DefaultSound
{
    private const int Roles = 3, WatchMs = 20000, StepMs = 250;
    private readonly string[,] before = new string[2, Roles];

    /// <summary>Запомнить выбор до подключения.</summary>
    public static DefaultSound Remember()
    {
        var sound = new DefaultSound();
        InBackground(() => Each((flow, role, id, _) => sound.before[flow, role] = id)).Join();
        return sound;
    }

    /// <summary>Следить за выбором, пока Windows ставит новое устройство.</summary>
    public void Keep() => InBackground(() =>
    {
        for (int time = 0; time < WatchMs; time += StepMs)
        {
            Each((flow, role, id, ours) =>
            {
                string old = before[flow, role];
                if (ours && old is not null && id != old) ((IPolicyConfig)new PolicyConfig()).SetDefaultEndpoint(old, role);
            });
            Thread.Sleep(StepMs);
        }
    });

    private static Thread InBackground(Action action)
    {
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException)
            {
                AppLogger.LogToGui($"Default sound device: {ex.Message}", true);
            }
        }) { IsBackground = true, Name = "Default sound" };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
        return thread;
    }

    private static void Each(Action<int, int, string, bool> action)
    {
        var devices = Devices();
        try
        {
            for (int flow = Render; flow <= Capture; flow++)
            {
                for (int role = 0; role < Roles; role++)
                {
                    if (devices.GetDefaultAudioEndpoint(flow, role, out var device) != 0) continue;
                    device.GetId(out string id);
                    action(flow, role, id, Read(device, AdapterName) is string name && name.Contains("DualSense"));
                    Marshal.ReleaseComObject(device);
                }
            }
        }
        finally
        {
            Marshal.ReleaseComObject(devices);
        }
    }

    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
    private class PolicyConfig { }

    // Не описан Microsoft, но не менялся с Windows 7: им же пользуются все переключатели звука.
    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        void GetMixFormat();
        void GetDeviceFormat();
        void ResetDeviceFormat();
        void SetDeviceFormat();
        void GetProcessingPeriod();
        void SetProcessingPeriod();
        void GetShareMode();
        void SetShareMode();
        void GetPropertyValue();
        void SetPropertyValue();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
    }
}
