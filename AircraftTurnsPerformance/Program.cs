
using System.Text.Json;
using AircraftTurnsPerformance.Services;
using AircraftTurnsPerformance.Domain;

namespace AircraftTurnsPerformance;

public class Program
{
    private const string FrontendCorsPolicy = "Frontend";

    public static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.AddServiceDefaults();

        builder.Services.AddSingleton<IAircraftTurnsRepository, BatchAircraftTurns>();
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
        // Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
        builder.Services.AddOpenApi();

        var app = builder.Build();

        app.MapDefaultEndpoints();

        // Configure the HTTP request pipeline.
        if (app.Environment.IsDevelopment())
        {
            app.MapOpenApi();
        }

        app.UseHttpsRedirection();

        app.UseCors(FrontendCorsPolicy);
        app.UseAuthorization();

        app.MapControllers();

        await app.RunAsync();
    }
}
