using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using StockNext.Storage.Models;

namespace StockNext.Storage;

public interface IConfigStore
{
    AppConfig Current { get; }
    Task<AppConfig> LoadAsync(CancellationToken ct = default);
    Task SaveAsync(AppConfig config, CancellationToken ct = default);
}

/// <summary>config.json 读写；文件损坏时返回默认值并保留一份 .bad 备份。</summary>
public sealed class JsonConfigStore : IConfigStore
{
    private static readonly StorageJsonContext Json = StorageJsonContext.Default;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public AppConfig Current { get; private set; } = new();

    public async Task<AppConfig> LoadAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            StoragePaths.Ensure();
            if (!File.Exists(StoragePaths.Config))
            {
                Current = new AppConfig();
                return Current;
            }

            await using var stream = File.OpenRead(StoragePaths.Config);
            Current = await JsonSerializer.DeserializeAsync(stream, Json.AppConfig, ct).ConfigureAwait(false)
                      ?? new AppConfig();
            return Current;
        }
        catch (Exception)
        {
            TryQuarantine();
            Current = new AppConfig();
            return Current;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(AppConfig config, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            StoragePaths.Ensure();
            var temp = StoragePaths.Config + ".tmp";
            await using (var stream = File.Create(temp))
                await JsonSerializer.SerializeAsync(stream, config, Json.AppConfig, ct).ConfigureAwait(false);
            File.Move(temp, StoragePaths.Config, overwrite: true);
            Current = config;
        }
        finally
        {
            _gate.Release();
        }
    }

    private static void TryQuarantine()
    {
        try
        {
            var backup = StoragePaths.Config + ".bad";
            if (File.Exists(backup))
                File.Delete(backup);
            File.Move(StoragePaths.Config, backup);
        }
        catch (Exception)
        {
            // 备份失败不影响启动。
        }
    }
}
