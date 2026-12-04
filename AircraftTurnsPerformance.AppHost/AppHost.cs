var builder = DistributedApplication.CreateBuilder(args);

builder.AddDotnetProject(
    "aircraftturnsperformance",
    @"..\AircraftTurnsPerformance\AircraftTurnsPerformance.csproj");

builder.Build().Run();