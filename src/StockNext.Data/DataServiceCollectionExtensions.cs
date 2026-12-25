using Microsoft.Extensions.DependencyInjection;
using StockNext.Data.Services;

namespace StockNext.Data;

public static class DataServiceCollectionExtensions
{
    public static IServiceCollection AddStockData(this IServiceCollection services)
    {
        services.AddSingleton<IStockDataService, StockDataService>();
        services.AddSingleton<IAiStrategyService, AiStrategyService>();
        services.AddSingleton<IFilingService, FilingService>();
        services.AddSingleton<ICninfoClient, CninfoClient>();
        return services;
    }
}
