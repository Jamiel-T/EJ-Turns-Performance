using AircraftTurnsPerformance.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AircraftTurnsPerformance.Tests.InMemory;

public sealed class AircraftTurnsWebApplicationFactory : WebApplicationFactory<Program>
{
    public List<AircraftTurn> Turns { get; } = [];

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IReadOnlyList<AircraftTurn>>();
            services.AddSingleton<IReadOnlyList<AircraftTurn>>(Turns);
        });
    }
}
