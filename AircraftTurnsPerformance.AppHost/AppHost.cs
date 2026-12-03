var builder = DistributedApplication.CreateBuilder(args);

builder.AddProject<Projects.AircraftTurnsPerformance_Server>("aircraftturnsperformance-server");

builder.Build().Run();
