using System.Text.Json;
using System.Text.Json.Serialization;

namespace WinFileOrganizer.Core;

public sealed class ConfigStore(string? configPath = null)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    private readonly SemaphoreSlim _gate = new(1, 1);
    public string ConfigPath { get; } = Path.GetFullPath(configPath ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WinFileOrganizer", "config.json"));

    public async Task<ConfigReadResult> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var stream = File.OpenRead(ConfigPath);
            if (stream.Length > 4_194_304) throw new JsonException("Config is too large.");
            var config = await JsonSerializer.DeserializeAsync<AppConfig>(stream, Json, cancellationToken).ConfigureAwait(false);
            if (config is null || config.Rules is null || config.WatchedDirectories is null ||
                config.SearchExtensions is null || config.Rules.Any(r => r is null || r.Extensions is null || r.Name is null || r.PathTemplate is null || r.DestinationDirectory is null) ||
                config.WatchedDirectories.Any(string.IsNullOrWhiteSpace) || config.SearchExtensions.Any(string.IsNullOrWhiteSpace))
                throw new JsonException("Incomplete configuration.");
            return new(config, null);
        }
        catch (FileNotFoundException) { return new(new(), null); }
        catch (DirectoryNotFoundException) { return new(new(), null); }
        catch (JsonException)
        {
            var backup = ConfigPath + $".corrupt-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}";
            try
            {
                File.Copy(ConfigPath, backup);
                return new(new(), $"Не удалось прочитать настройки. Создана резервная копия: {backup}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new(new(), "Настройки повреждены. Исходный файл оставлен без изменений.");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new(new(), $"Не удалось открыть настройки: {ex.Message}");
        }
        finally { _gate.Release(); }
    }

    public async Task SaveAsync(AppConfig config, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        var temporary = ConfigPath + $".{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath)!);
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await JsonSerializer.SerializeAsync(stream, config, Json, cancellationToken).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, ConfigPath, overwrite: true);
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            finally { _gate.Release(); }
        }
    }
}
