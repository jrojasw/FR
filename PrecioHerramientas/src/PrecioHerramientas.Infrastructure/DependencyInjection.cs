using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PrecioHerramientas.Core.Abstractions;
using PrecioHerramientas.Core.Queries;
using PrecioHerramientas.Core.Services;
using PrecioHerramientas.Infrastructure.Persistence;
using PrecioHerramientas.Infrastructure.Queries;
using PrecioHerramientas.Infrastructure.Repositories;

namespace PrecioHerramientas.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = ConnectionStrings.Resolve(configuration);

        services.AddDbContext<AppDbContext>(options => ConfigureDbContext(options, connectionString));

        services.AddScoped<IStoreRepository, StoreRepository>();
        services.AddScoped<IProductRepository, ProductRepository>();
        services.AddScoped<IOfferRepository, OfferRepository>();
        services.AddScoped<IScrapeRunRepository, ScrapeRunRepository>();
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped<ICatalogQueries, CatalogQueries>();
        services.AddScoped<IClickRepository, ClickRepository>();
        services.AddScoped<IClickReports, ClickReports>();
        services.AddScoped<ITextRepairService, Maintenance.TextRepairService>();
        services.AddMemoryCache();
        services.AddScoped<Seo.SitemapProvider>();
        return services;
    }

    internal static void ConfigureDbContext(DbContextOptionsBuilder options, string connectionString) =>
        options
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history"))
            .UseSnakeCaseNamingConvention();
}
