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

/// <summary>
/// config.json 读写；文件损坏时返回默认值并保留一份 .bad 备份。
/// Tushare Token 同时写入数据目录 tushare.json：即便 config.json 被重置，
/// 只要 tushare.json 还在就能自动恢复；两个文件任一存在即可。
/// </summary>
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
            }
            else
            {
                try
                {
                    await using var stream = File.OpenRead(StoragePaths.Config);
                    Current = await JsonSerializer.DeserializeAsync(stream, Json.AppConfig, ct).ConfigureAwait(false)
                              ?? new AppConfig();
                }
                catch (Exception)
                {
                    TryQuarantine();
                    Current = new AppConfig();
                }
            }

            // 兜底：config.json 里没有 token 时，从独立的 tushare.json 恢复。
            if (string.IsNullOrWhiteSpace(Current.TushareToken))
            {
                var stored = await ReadTushareRecordAsync(ct).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(stored?.Token))
                    Current.TushareToken = stored.Token.Trim();
            }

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

            await WriteTushareRecordAsync(config.TushareToken, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private static async Task<TushareTokenRecord?> ReadTushareRecordAsync(CancellationToken ct)
    {
        try
        {
            if (!File.Exists(StoragePaths.TushareConfig))
                return null;
            await using var stream = File.OpenRead(StoragePaths.TushareConfig);
            return await JsonSerializer.DeserializeAsync(stream, Json.TushareTokenRecord, ct).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static async Task WriteTushareRecordAsync(string? token, CancellationToken ct)
    {
        try
        {
            var trimmed = (token ?? string.Empty).Trim();
            if (trimmed.Length == 0)
            {
                if (File.Exists(StoragePaths.TushareConfig))
                    File.Delete(StoragePaths.TushareConfig);
                return;
            }

            var record = new TushareTokenRecord
            {
                Token = trimmed,
                SavedAt = DateTime.Now,
                Note = "Tushare Pro token（本地保存，不会上传到别处）"
            };
            var temp = StoragePaths.TushareConfig + ".tmp";
            await using (var stream = File.Create(temp))
                await JsonSerializer.SerializeAsync(stream, record, Json.TushareTokenRecord, ct).ConfigureAwait(false);
            File.Move(temp, StoragePaths.TushareConfig, overwrite: true);
        }
        catch (Exception)
        {
            // tushare.json 写入失败不影响 config.json 中的 token。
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
