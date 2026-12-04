
using System.Text.Json;
using AircraftTurnsPerformance.Batch;
using AircraftTurnsPerformance.Services;
using AircraftTurnsPerformance.Domain;

namespace AircraftTurnsPerformance;

public class Program
{
    private const string FrontendCorsPolicy = "Frontend";

    private static BatchAircraftTurns LoadTurns(IServiceProvider services) =>
        BatchAircraftTurns.Load(
            services.GetRequiredService<IConfiguration>(),
            services.GetRequiredService<ILogger<AircraftTurnProcessor>>(),
            CancellationToken.None).GetAwaiter().GetResult();

    /// <summary>Configures and runs the API, loading aircraft turns before serving requests.</summary>
    /// <param name="args">The command-line configuration arguments.</param>
    /// <returns>A task that completes when the host stops.</returns>
    public static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        builder.Services.AddSingleton<IAircraftTurnsRepository>(LoadTurns);
        builder.Services.AddScoped<AirportTurns>();
        builder.Services.AddSingleton<IAirports, FileAirports>();
        builder.Services.AddScoped<AirportsPerformance>();

        builder.Services.AddCors(options =>
        {
            options.AddPolicy(FrontendCorsPolicy, policy =>
            {
                policy.WithOrigins("http://localhost:5173")
                    .AllowAnyHeader()
                    .AllowAnyMethod();
            });
        });

        builder.Services.AddControllers()
            .AddJsonOptions(options => options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase);
        builder.Services.AddOpenApi();

        var app = builder.Build();

        // Resolve eagerly so a missing or invalid events file stops startup.
        app.Services.GetRequiredService<IAircraftTurnsRepository>();

        app.MapOpenApi();
        app.UseSwaggerUI(options =>
        {
            options.SwaggerEndpoint("../openapi/v1.json", "Aircraft Turns Performance API v1");
        });

        app.UseHttpsRedirection();

        app.UseCors(FrontendCorsPolicy);
        app.UseAuthorization();

        app.MapControllers();

        await app.RunAsync();
    }
}
