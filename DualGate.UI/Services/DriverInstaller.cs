using System.Diagnostics;
using System.Security.Cryptography;
using CoreApp = DS4WinWPF.App;

namespace DualGate.Services;

/// <param name="Sha256">Сумма установщика. Файл в готовом выпуске на GitHub владелец может заменить, а запускаем мы его с правами администратора.</param>
public sealed record DriverPackage(string Url, string Sha256)
{
    public string FileName => Path.GetFileName(Url);
}

/// <summary>Скачивает и запускает установщик драйвера. Скачанное остаётся в папке extras,
/// оттуда же берётся копия, если скачать не вышло.</summary>
public static class DriverInstaller
{
    private static readonly TimeSpan NetworkTimeout = TimeSpan.FromSeconds(30);
    private static readonly string LocalFolder = Path.Combine(AppContext.BaseDirectory, "extras");

    public static async Task InstallAsync(DriverPackage package, Action<string> report)
    {
        // Запускаем не из extras, а из своей папки со случайным именем: установщик не подменят заранее подложенным файлом.
        string folder = Directory.CreateTempSubdirectory("DualGate").FullName;
        try
        {
            string file = Path.Combine(folder, package.FileName);
            using var locked = await GetAsync(package, file, report);
            report(Loc.Get("Resources:Installing"));
            using var process = Process.Start(new ProcessStartInfo(file) { UseShellExecute = true });
            await process.WaitForExitAsync();
        }
        finally
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Кладёт проверенный установщик в <paramref name="file"/>. Пока поток открыт, файл нельзя изменить.</summary>
    private static async Task<FileStream> GetAsync(DriverPackage package, string file, Action<string> report)
    {
        try
        {
            await DownloadAsync(package.Url, file, report);
            var stream = await OpenCheckedAsync(package, file);
            Keep(package, file);
            return stream;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or InvalidDataException)
        {
            string local = Path.Combine(LocalFolder, package.FileName);
            if (!File.Exists(local)) throw;
            Log.Add($"{package.FileName}: {ex.Message} Using the copy from {LocalFolder}", warning: true);
            File.Copy(local, file, overwrite: true);
            return await OpenCheckedAsync(package, file);
        }
    }

    /// <summary>Сохраняет проверенный установщик в extras. Не вышло (папка только для чтения) — установке это не мешает.</summary>
    private static void Keep(DriverPackage package, string file)
    {
        string local = Path.Combine(LocalFolder, package.FileName), part = local + ".part";
        try
        {
            Directory.CreateDirectory(LocalFolder);
            File.Copy(file, part, overwrite: true);
            File.Move(part, local, overwrite: true); // чтобы не осталась половина файла
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Add($"{local}: {ex.Message}", warning: true);
        }
    }

    private static async Task DownloadAsync(string url, string file, Action<string> report)
    {
        using var timeout = new CancellationTokenSource(NetworkTimeout);
        using var response = await CoreApp.requestClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        long total = response.Content.Headers.ContentLength ?? 0, done = 0;
        await using var input = await response.Content.ReadAsStreamAsync(timeout.Token);
        await using var output = File.Create(file);
        byte[] buffer = new byte[81920];
        while (true)
        {
            timeout.CancelAfter(NetworkTimeout); // ждём не весь файл, а очередную часть
            int read = await input.ReadAsync(buffer, timeout.Token);
            if (read == 0) break;
            await output.WriteAsync(buffer.AsMemory(0, read), timeout.Token);
            done += read;
            if (total > 0) report(Loc.Get("Resources:Downloading").Replace("*number*", (done * 100 / total).ToString()));
        }
    }

    private static async Task<FileStream> OpenCheckedAsync(DriverPackage package, string file)
    {
        var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            string sum = Convert.ToHexString(await SHA256.HashDataAsync(stream));
            if (sum.Equals(package.Sha256, StringComparison.OrdinalIgnoreCase)) return stream;
            throw new InvalidDataException($"{package.FileName}: SHA-256 does not match.");
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }
}
