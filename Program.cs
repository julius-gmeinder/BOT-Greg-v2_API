using BOT_Greg_v2_API.Data;
using BOT_Greg_v2_API.Repos;
using BOT_Greg_v2_API.Services;
using BOT_Greg_v2_API.Services.Alerts;
using BOT_Greg_v2_API.Services.Logging;
using BOT_Greg_v2_API.Utils;
using Microsoft.EntityFrameworkCore;

namespace BOT_Greg_v2_API;

public class Program
{
    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        builder.Services.AddControllers();
        builder.Services.AddSwaggerGen();
        builder.Services.AddMemoryCache();
        builder.Services.AddHttpContextAccessor();

        // Logging
        builder.Logging.ClearProviders();
        builder.Logging.AddConsole(options =>
        {
            options.FormatterName = LoggingFormatter.FormatterName;
        });
        builder.Logging.AddConsoleFormatter<LoggingFormatter, LoggingFormatterOptions>();

        // every log is also saved in the database, except the ones of the database itself:
        // if it is not reachable, every failed try to save the logs would create new logs
        builder.Services.AddSingleton<LogQueue>();
        builder.Services.AddSingleton<ILoggerProvider, DatabaseLoggerProvider>();
        builder.Logging.AddFilter<DatabaseLoggerProvider>("Microsoft.EntityFrameworkCore", LogLevel.None);
        builder.Logging.AddFilter<DatabaseLoggerProvider>("MySqlConnector", LogLevel.None);

        string connString = builder.Configuration.GetConnectionString("BotGregDb")!;
        builder.Services.AddDbContextPool<BotGregDbContext>(options =>
        {
            options
                .UseLazyLoadingProxies()
                .UseMySql(connString, ServerVersion.AutoDetect(connString));
        });

        builder.Services.AddHttpClient<LiquipediaService>()
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
            {
                AutomaticDecompression = System.Net.DecompressionMethods.GZip
            });

        builder.Services.AddHttpClient<VrsService>()
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
            {
                AutomaticDecompression = System.Net.DecompressionMethods.GZip
            });

        // Repos
        builder.Services.AddScoped<GuildsRepo>();
        builder.Services.AddScoped<RolesRepo>();
        builder.Services.AddScoped<AlertsRepo>();
        builder.Services.AddScoped<FiltersRepo>();
        builder.Services.AddScoped<RoleLinksRepo>();
        builder.Services.AddScoped<AlertsHistoryRepo>();
        builder.Services.AddScoped<AlertsGuildHistoryRepo>();
        builder.Services.AddScoped<GuildAuditLogsRepo>();
        builder.Services.AddScoped<AutocompleteRepo>();

        // Alerts
        builder.Services.AddSingleton<AlertStreamService>();
        builder.Services.AddScoped<FilterService>();
        builder.Services.AddScoped<AlertsHelper>();
        builder.Services.AddScoped<MatchAlertsService>();
        builder.Services.AddScoped<MatchDelaysService>();
        builder.Services.AddScoped<ResultAlertsService>();

        // Backgroundworker (services are stopped in reverse order, so the LogWriter still saves the last logs of the others)
        builder.Services.AddHostedService<LogWriter>();
        builder.Services.AddHostedService<BackgroundWorker>();
        builder.Services.AddHostedService<AlertStreamHeartbeat>();

        var app = builder.Build();
        
        if (app.Environment.IsProduction())
        {
            // Apply pending migrations automatically in prod
            using (var scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<BotGregDbContext>();
                db.Database.Migrate();
            }
        }

        if (app.Environment.IsDevelopment())
        {
            app.UseSwagger();
            app.UseSwaggerUI(options =>
            {
                options.SwaggerEndpoint("/swagger/v1/swagger.json", "API Docs");
                options.RoutePrefix = string.Empty;
            });
        }

        app.UseAuthorization();
        app.MapControllers();
        app.Run();
    }
}
