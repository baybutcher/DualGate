using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using DS4Windows;
using DS4WinWPF.DS4Forms.ViewModels;
using Microsoft.Win32;

namespace DualGate.Services;

/// <summary>Ищет программы для автопрофилей: игры Steam, меню «Пуск», папка. Работает в фоне.</summary>
public sealed partial class ProgramFinder
{
    // Установщики, удаление, отчёты об ошибках и античит окна игры не создают.
    [GeneratedRegex("setup|install|^unins|redist|dotnet|crash|report|prereq|^be(service|client)|_be$|anticheat|_eac|subprocess|updater?$|webhelper",
        RegexOptions.IgnoreCase)]
    private static partial Regex Helper();

    [GeneratedRegex("redist|^_?commonredist|^battleye$|anticheat|^directx$|^prerequisites$", RegexOptions.IgnoreCase)]
    private static partial Regex HelperFolder();

    [GeneratedRegex("\"path\"\\s+\"(.+?)\"")]
    private static partial Regex LibraryPath();

    // Ярлык игры Riot ведёт на общий клиент, а какую игру он запустит — в параметрах.
    [GeneratedRegex(@"--launch-product=([\w-]+)\s+--launch-patchline=([\w-]+)")]
    private static partial Regex RiotGame();

    [GeneratedRegex("product_install_full_path:\\s*\"(.+?)\"")]
    private static partial Regex RiotFolder();

    private readonly HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

    public List<string> Files { get; } = [];

    /// <summary>Название программы по её файлу: имя ярлыка или папки игры.</summary>
    public Dictionary<string, string> Names { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Папки, которые Windows не дала прочитать.</summary>
    public List<string> Denied { get; } = [];

    public void AddSteam()
    {
        foreach (string games in SteamFolders())
        {
            foreach (string game in Entries(games, folders: true))
            {
                var found = Game(game);
                foreach (string file in found) Add(file);
                if (MainOf(found) is not { } main) continue;
                Names[main] = Path.GetFileName(game);
            }
        }
    }

    private List<string> Game(string folder)
    {
        var found = Walk(folder, ".exe").Where(f => !IsHelper(f)).ToList();
        // У игр на Unreal окно создаёт этот файл, а в корне лежит только запускающая его заглушка.
        var shipping = found.FindAll(f => f.EndsWith("-Shipping.exe", StringComparison.OrdinalIgnoreCase));
        return shipping.Count > 0 ? shipping : found;
    }

    private static string MainOf(List<string> files) => files.MaxBy(f => new FileInfo(f).Length);

    /// <summary>Закреплённое в «Пуске». Если Windows не отдаёт этот список — все ярлыки меню.</summary>
    /// <param name="resolve">Куда ведёт ярлык: файл и он же с параметрами.</param>
    public void AddStartMenu(Func<string, (string File, string Command)> resolve)
    {
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";
        var links = Pinned();
        if (links.Count == 0)
        {
            links = [.. new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms }
                .SelectMany(menu => Walk(Environment.GetFolderPath(menu), ".lnk"))];
            Denied.Clear(); // эти папки выбрал не пользователь
        }
        foreach (string link in links)
        {
            var (file, command) = resolve(link);
            file = RiotFile(command) ?? file;
            // Части самой Windows — настройки, консоли, службы — профиль не меняют.
            if (string.IsNullOrEmpty(file) || file.StartsWith(windows, StringComparison.OrdinalIgnoreCase)
                || !file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(file)
                || Path.GetFileName(file).StartsWith("DualGate", StringComparison.OrdinalIgnoreCase)
                || Path.GetFileName(file).StartsWith("DS4Windows", StringComparison.OrdinalIgnoreCase)) continue;
            Add(file);
            Names.TryAdd(file, Path.GetFileNameWithoutExtension(link));
        }
    }

    // Самого списка в открытом виде Windows не хранит, но выгружает его этой командой.
    private static List<string> Pinned()
    {
        string file = Path.Combine(Path.GetTempPath(), $"ds4w-{Guid.NewGuid():N}.json");
        try
        {
            var start = new ProcessStartInfo("powershell.exe", "-NoProfile -NonInteractive -Command \"Export-StartLayout -Path $env:DS4W_PINS\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                Environment = { ["DS4W_PINS"] = file },
            };
            using var process = Process.Start(start);
            if (!process.WaitForExit(10_000)) process.Kill();
            if (!File.Exists(file)) return [];
            using var json = JsonDocument.Parse(File.ReadAllText(file));
            return [.. json.RootElement.GetProperty("pinnedList").EnumerateArray()
                .Select(pin => pin.TryGetProperty("desktopAppLink", out var link) ? Environment.ExpandEnvironmentVariables(link.GetString()) : null)
                .Where(File.Exists)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException
            or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return []; // в Windows 10 выгрузка другого вида
        }
        finally
        {
            try { File.Delete(file); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private string RiotFile(string command)
    {
        if (RiotGame().Match(command ?? "") is not { Success: true } game) return null;
        string name = $"{game.Groups[1].Value}.{game.Groups[2].Value}";
        string settings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "Riot Games", "Metadata", name, name + ".product_settings.yaml");
        try
        {
            var folder = RiotFolder().Match(File.ReadAllText(settings));
            return folder.Success ? MainOf(Game(Path.GetFullPath(folder.Groups[1].Value))) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public void AddFolder(string folder)
    {
        foreach (string file in Walk(folder, ".exe")) Add(file);
    }

    private void Add(string file)
    {
        if (!IsHelper(file) && seen.Add(file)) Files.Add(file);
    }

    private static bool IsHelper(string file) => Helper().IsMatch(Path.GetFileNameWithoutExtension(file));

    // Стандартный обход папок обрывается на первой закрытой, поэтому заходим в каждую сами.
    private IEnumerable<string> Walk(string root, string extension)
    {
        var folders = new Stack<string>([root]);
        while (folders.TryPop(out string folder))
        {
            foreach (string file in Entries(folder, folders: false))
                if (file.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) yield return file;
            foreach (string inner in Entries(folder, folders: true))
                if (!HelperFolder().IsMatch(Path.GetFileName(inner))) folders.Push(inner);
        }
    }

    private string[] Entries(string folder, bool folders)
    {
        // Ссылки на другие папки пропускаем: по ним можно ходить кругами.
        var options = new EnumerationOptions { IgnoreInaccessible = false, AttributesToSkip = folders ? FileAttributes.ReparsePoint : 0 };
        try
        {
            return folders ? Directory.GetDirectories(folder, "*", options) : Directory.GetFiles(folder, "*", options);
        }
        catch (UnauthorizedAccessException)
        {
            if (!Denied.Contains(folder)) Denied.Add(folder);
        }
        catch (IOException) { } // папку удалили или диск отключили
        return [];
    }

    /// <summary>Папки с играми во всех библиотеках Steam и своя папка из настроек.</summary>
    private static List<string> SteamFolders()
    {
        var folders = new List<string>();
        if (Global.UseCustomSteamFolder) folders.Add(Global.CustomSteamFolder);
        if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) is string steam)
        {
            var libraries = new List<string> { steam };
            try
            {
                string list = File.ReadAllText(Path.Combine(steam, "steamapps", "libraryfolders.vdf"));
                libraries.AddRange(LibraryPath().Matches(list).Select(m => m.Groups[1].Value.Replace(@"\\", @"\")));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            folders.AddRange(libraries.Select(l => Path.GetFullPath(Path.Combine(l, "steamapps", "common"))));
        }
        return [.. folders.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Строка списка со значком. Null — файл открыть не удалось.</summary>
    public static ProgramItem Item(string file)
    {
        try
        {
            return new ProgramItem(file);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return null; // Windows не отдаёт значки файлов из сети
        }
    }
}
