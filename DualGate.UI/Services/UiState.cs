using System.Text.Json;

namespace DualGate.Services;

/// <summary>То, что касается только нового окна: размер и боковая панель. Всё остальное — в <see cref="AppSettings"/>.</summary>
public sealed class UiState
{
    /// <summary>Своя папка нового интерфейса: состояние окна и crash.log.</summary>
    public static string Folder { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DualGate");

    private static string FilePath => Path.Combine(Folder, "ui.json");

    private static UiState current;
    public static UiState Current => current ??= Load();

    public bool PaneOpen { get; set; } = true;
    public int WindowWidth { get; set; }
    public int WindowHeight { get; set; }

    /// <summary>Сворачивание в панель задач уже включали. Дальше решает пользователь.</summary>
    public bool TaskbarDefaultSet { get; set; }

    /// <summary>Чем создавать виртуальные Xbox 360 и DS4.</summary>
    public DriverChoice VirtualDriver { get; set; }

    /// <summary>Принимать команды игровых модов, сделанных для DSX.</summary>
    public bool DsxMods { get; set; }
    public int DsxPort { get; set; } = DS4Windows.DsxServer.DefaultPort;

    /// <summary>Контроллеры, отмеченные в HidHide этой программой, а не пользователем.</summary>
    public List<string> HiddenDevices { get; set; } = [];

    /// <summary>Скрывать ли геймпад: «адрес|подключение» → выбор пользователя. Для Bluetooth и провода отдельно.</summary>
    public Dictionary<string, bool> HidePads { get; set; } = [];

    /// <summary>Скрывать ли геймпады, которых в списке ещё нет. Пусто — брать общую настройку прежних версий.</summary>
    public bool? HideNewPads { get; set; }

    /// <summary>Адреса геймпадов, карточки которых свёрнуты.</summary>
    public List<string> CollapsedPads { get; set; } = [];

    /// <summary>Названия программ в автопрофилях: путь → имя ярлыка или игры.</summary>
    public Dictionary<string, string> ProgramNames { get; set; } = [];

    /// <summary>Ширины столбцов таблицы слотов, если их меняли.</summary>
    public double[] SlotColumns { get; set; }

    /// <summary>Поправка гироскопа, измеренная в покое: адрес контроллера → рыскание, тангаж, крен.</summary>
    public Dictionary<string, int[]> GyroOffsets { get; set; } = [];

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Add($"{FilePath}: {ex.Message}", warning: true);
        }
    }

    private static UiState Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<UiState>(File.ReadAllText(FilePath)) ?? new UiState();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return new UiState();
    }
}