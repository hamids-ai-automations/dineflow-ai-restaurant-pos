using DineFlow.AI.Abstractions;
using DineFlow.AI.Copilot;
using DineFlow.AI.Intelligence;
using DineFlow.AI.Providers;
using DineFlow.Application.Abstractions;
using DineFlow.Application.Receipts;
using DineFlow.Application.Services;
using DineFlow.Infrastructure.Persistence;
using DineFlow.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DineFlow.Infrastructure.DependencyInjection;

/// <summary>
/// Single composition root. Desktop, Kitchen Display and the API all call
/// <see cref="AddDineFlow"/> so they share exactly the same business rules and data access.
/// </summary>
public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddDineFlow(this IServiceCollection services, IConfiguration configuration) =>
        services
            .AddDineFlowInfrastructure(configuration)
            .AddDineFlowApplication()
            .AddDineFlowAi(configuration);

    public static IServiceCollection AddDineFlowInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var provider = configuration["Database:Provider"] ?? "Sqlite";
        var connectionString = configuration.GetConnectionString("Default") ?? "Data Source=dineflow.db";

        services.AddDbContext<DineFlowDbContext>(options =>
        {
            if (provider.Equals("Postgres", StringComparison.OrdinalIgnoreCase) ||
                provider.Equals("PostgreSql", StringComparison.OrdinalIgnoreCase))
                options.UseNpgsql(connectionString);
            else
                options.UseSqlite(connectionString);
        });

        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<IUserContext, UserContext>();

        return services;
    }

    public static IServiceCollection AddDineFlowApplication(this IServiceCollection services)
    {
        services.AddScoped<OrderService>();
        services.AddScoped<InventoryService>();
        services.AddScoped<AuthService>();
        services.AddScoped<AnalyticsService>();
        services.AddScoped<ReceiptService>();
        return services;
    }

    public static IServiceCollection AddDineFlowAi(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection("Ai");
        var options = new LanguageModelOptions
        {
            Enabled = ReadBool(section, "Enabled", false),
            Provider = section["Provider"] ?? "openai-compatible",
            BaseUrl = section["BaseUrl"] ?? "https://api.openai.com/v1",
            Model = section["Model"] ?? "gpt-4o-mini",
            // Key must come from the environment (or user secrets); never from a committed file.
            ApiKey = Environment.GetEnvironmentVariable("DINEFLOW_AI_API_KEY") ?? section["ApiKey"] ?? string.Empty,
            TimeoutSeconds = ReadInt(section, "TimeoutSeconds", 20),
            InputCostPer1KTokens = ReadDecimal(section, "InputCostPer1KTokens", 0m),
            OutputCostPer1KTokens = ReadDecimal(section, "OutputCostPer1KTokens", 0m)
        };

        services.AddSingleton(options);
        services.AddSingleton<ILanguageModel>(_ =>
        {
            // No key configured -> deterministic offline copilot. The UI is never blocked on an API.
            if (string.IsNullOrWhiteSpace(options.ApiKey))
                return new OfflineLanguageModel();

            return new OpenAiCompatibleLanguageModel(options, new HttpClient { Timeout = TimeSpan.FromSeconds(30) });
        });

        services.AddScoped<MenuEngineeringService>();
        services.AddScoped<SalesForecastService>();
        services.AddScoped<InventoryForecastService>();
        services.AddScoped<AnomalyDetectionService>();
        services.AddScoped<MarketingCopyService>();
        services.AddScoped<InvoiceTextParser>();
        services.AddScoped<IRestaurantCopilot, RestaurantCopilot>();

        return services;
    }

    private static bool ReadBool(IConfiguration section, string key, bool fallback) =>
        bool.TryParse(section[key], out var value) ? value : fallback;

    private static int ReadInt(IConfiguration section, string key, int fallback) =>
        int.TryParse(section[key], out var value) ? value : fallback;

    private static decimal ReadDecimal(IConfiguration section, string key, decimal fallback) =>
        decimal.TryParse(section[key], System.Globalization.NumberStyles.Any,
            System.Globalization.CultureInfo.InvariantCulture, out var value) ? value : fallback;
}

/// <summary>Creates and seeds the database once at start-up.</summary>
public static class DatabaseInitializer
{
    public static async Task InitializeAsync(IServiceProvider services, CancellationToken ct = default)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DineFlowDbContext>();

        await db.Database.EnsureCreatedAsync(ct);
        await DatabaseSeeder.SeedAsync(db, ct);
    }
}
