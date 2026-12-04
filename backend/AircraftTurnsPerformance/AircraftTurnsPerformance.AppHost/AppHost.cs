var builder = DistributedApplication.CreateBuilder(args);

builder.AddDotnetProject(
    "aircraft-turns-api",
    "../AircraftTurnsPerformance/AircraftTurnsPerformance.csproj");

builder.Build().Run();
