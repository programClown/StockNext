using Microsoft.Extensions.DependencyInjection;
using StockNext.Storage.Sqlite;

namespace StockNext.Storage;

public static class StorageServiceCollectionExtensions
{
    public static IServiceCollection AddStockStorage(this IServiceCollection services)
    {
        StoragePaths.Ensure();
        services.AddSingleton<IConfigStore, JsonConfigStore>();
        services.AddSingleton(new StockDatabase(StoragePaths.Database));
        return services;
    }
}
