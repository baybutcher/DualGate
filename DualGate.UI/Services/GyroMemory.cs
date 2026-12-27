using DS4Windows;
using Microsoft.UI.Dispatching;

namespace DualGate.Services;

/// <summary>
/// Помнит поправку гироскопа каждого контроллера. Ядро измеряет её, когда контроллер лежит неподвижно,
/// а при следующем подключении прежняя действует сразу, пока не измерена новая.
/// </summary>
public static class GyroMemory
{
    public static void Attach(DispatcherQueue ui) => DS4Devices.PostDS4Init += device =>
    {
        if (!device.isValidSerial()) return; // без своего адреса контроллеры не различить
        string address = device.getMacAddress();
        if (UiState.Current.GyroOffsets.TryGetValue(address, out int[] saved) && saved is { Length: 3 })
            device.SixAxis.SetGyroOffset(saved[0], saved[1], saved[2]);
        device.SixAxis.GyroOffsetFound += (x, y, z) => ui.TryEnqueue(() => Remember(address, [x, y, z]));
    };

    private static void Remember(string address, int[] offset)
    {
        var known = UiState.Current.GyroOffsets;
        if (known.TryGetValue(address, out int[] saved) && saved.AsSpan().SequenceEqual(offset)) return;
        // Новый словарь, а не правка старого: его в это время может читать поток поиска контроллеров.
        UiState.Current.GyroOffsets = new(known) { [address] = offset };
        UiState.Current.Save();
    }
}
