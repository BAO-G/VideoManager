using System.Text.Json;
using VideoManager.Core.Constants;

namespace VideoManager.App.Services;

/// <summary>
/// 本地设置服务：基于 JSON 文件持久化键值对，替代 unpackaged 模式下不可用的 ApplicationData.LocalSettings。
/// </summary>
public interface ILocalSettingsService
{
    /// <summary>读取指定键的设置值。</summary>
    Task<T?> ReadAsync<T>(string key, CancellationToken ct = default);

    /// <summary>写入指定键的设置值。</summary>
    Task WriteAsync<T>(string key, T value, CancellationToken ct = default);
}

/// <summary>
/// 本地设置服务实现：将设置存储在 %LocalAppData%\VideoManager\settings.json 中。
/// </summary>
public sealed class LocalSettingsService : ILocalSettingsService, IDisposable
{
    private readonly string _settingsPath;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private Dictionary<string, JsonElement>? _cache;
    private bool _disposed;

    public LocalSettingsService()
    {
        string baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(baseDir))
        {
            baseDir = AppContext.BaseDirectory;
        }

        string appDir = Path.Combine(baseDir, AppConstants.AppName);
        Directory.CreateDirectory(appDir);
        _settingsPath = Path.Combine(appDir, "settings.json");
    }

    /// <inheritdoc />
    public async Task<T?> ReadAsync<T>(string key, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _cache ??= await LoadAsync(ct).ConfigureAwait(false);
            if (_cache.TryGetValue(key, out var element))
            {
                return element.Deserialize<T>();
            }

            return default;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <inheritdoc />
    public async Task WriteAsync<T>(string key, T value, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _cache ??= await LoadAsync(ct).ConfigureAwait(false);
            _cache[key] = JsonSerializer.SerializeToElement(value, JsonOptions);
            await SaveAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>从磁盘加载全部设置。</summary>
    private async Task<Dictionary<string, JsonElement>> LoadAsync(CancellationToken ct)
    {
        if (!File.Exists(_settingsPath))
        {
            return new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        }

        await using var stream = File.OpenRead(_settingsPath);
        var dict = await JsonSerializer.DeserializeAsync<Dictionary<string, JsonElement>>(stream, JsonOptions, ct)
            .ConfigureAwait(false);
        return dict ?? new Dictionary<string, JsonElement>(StringComparer.Ordinal);
    }

    /// <summary>将全部设置写回磁盘。</summary>
    private async Task SaveAsync(CancellationToken ct)
    {
        await using var stream = File.Create(_settingsPath);
        await JsonSerializer.SerializeAsync(stream, _cache, JsonOptions, ct).ConfigureAwait(false);
    }

    private static JsonSerializerOptions JsonOptions => new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _lock.Dispose();
    }
}
