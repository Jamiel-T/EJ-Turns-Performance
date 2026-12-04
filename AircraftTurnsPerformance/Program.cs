
using System.Text.Json;
using AircraftTurnsPerformance.Services;
using AircraftTurnsPerformance.Domain;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace AircraftTurnsPerformance;

public class Program
{
    private const string FrontendCorsPolicy = "Frontend";

    private static async Task<IReadOnlyList<AircraftTurn>> LoadTurns(IServiceProvider services)
    {
        var configuration = services.GetRequiredService<IConfiguration>();
        var logger = services.GetRequiredService<ILogger<DerivedAircraftTurns>>();
        var path = configuration["TurnEventsPath"] ?? Path.Combine(AppContext.BaseDirectory, "turn-events.json");
        await using var input = File.OpenRead(path);
        var events = await TurnEventReader.ReadAsync(input, CancellationToken.None);
        return new DerivedAircraftTurns(events, logger).All();
    }

    private static void ConfigureTelemetry(WebApplicationBuilder builder)
    {
        var endpoint = OtlpEndpoint("OTEL_EXPORTER_OTLP_ENDPOINT");
        var tracesEndpoint = OtlpEndpoint("OTEL_EXPORTER_OTLP_TRACES_ENDPOINT");
        var metricsEndpoint = OtlpEndpoint("OTEL_EXPORTER_OTLP_METRICS_ENDPOINT");
        var logsEndpoint = OtlpEndpoint("OTEL_EXPORTER_OTLP_LOGS_ENDPOINT");

        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(
                Environment.GetEnvironmentVariable("OTEL_SERVICE_NAME") ?? "AircraftTurnsPerformance"))
            .WithTracing(tracing =>
            {
                tracing.AddAspNetCoreInstrumentation();
                if (endpoint is not null || tracesEndpoint is not null)
                {
                    tracing.AddOtlpExporter(options =>
                    {
                        if (tracesEndpoint is not null)
                        {
                            options.Endpoint = tracesEndpoint;
                        }
                    });
                }
            })
            .WithMetrics(metrics =>
            {
                metrics.AddAspNetCoreInstrumentation().AddMeter("System.Runtime");
                if (endpoint is not null || metricsEndpoint is not null)
                {
                    metrics.AddOtlpExporter(options =>
                    {
                        if (metricsEndpoint is not null)
                        {
                            options.Endpoint = metricsEndpoint;
                        }
                    });
                }
            })
            .WithLogging(logging =>
            {
                if (endpoint is not null || logsEndpoint is not null)
                {
                    logging.AddOtlpExporter(options =>
                    {
                        if (logsEndpoint is not null)
                        {
                            options.Endpoint = logsEndpoint;
                        }
                    });
                }
            }, options =>
            {
                options.IncludeFormattedMessage = true;
                options.IncludeScopes = true;
            });
    }

    private static Uri? OtlpEndpoint(string name)
    {
        var value = Environment.GetEnvironmentVariable(name);
        if (value is null)
        {
            return null;
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException($"{name} must be an absolute HTTP or HTTPS URI.");
        }

        return uri;
    }

    /// <summary>Configures and runs the API, loading aircraft turns before serving requests.</summary>
    /// <param name="args">The command-line configuration arguments.</param>
    /// <returns>A task that completes when the host stops.</returns>
    public static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        ConfigureTelemetry(builder);
        builder.Services.AddSingleton<IReadOnlyList<AircraftTurn>>(
            services => LoadTurns(services).GetAwaiter().GetResult());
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
        app.Services.GetRequiredService<IReadOnlyList<AircraftTurn>>();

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
