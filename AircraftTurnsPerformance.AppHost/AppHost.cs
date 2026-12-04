var builder = DistributedApplication.CreateBuilder(args);

builder.AddDotnetProject(
    "aircraftturnsperformance-server",
    @"..\AircraftTurnsPerformance.Server\AircraftTurnsPerformance.Server.csproj");

builder.Build().Run();
