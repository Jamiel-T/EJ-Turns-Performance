# Project Instructions

## Architecture

- The .NET solution contains the API, Aspire AppHost, domain aggregator, one-shot input importer, PostgreSQL persistence using Entity Framework Core, and tests.
- The importer reads `AircraftTurnsPerformance.Input/turn-events.json`, orders events by timestamp, and processes each against PostgreSQL. The domain adds operations directly only to completed turns whose interval contains the event time; otherwise it stores them as pending and applies matching events when a turn becomes complete. A completed arrival starts an existing startless turn when its end is later than the arrival, or splits a containing completed turn into earlier and later intervals. Completed turns are stored in `aircraft_turns`, which the API reads.
- Event times are airport-local wall-clock values. Turn boundaries are persisted as PostgreSQL `timestamp without time zone`; timestamps are not converted to UTC.

## Local Development

- Run the complete system with Docker using `docker compose --profile app up --build`. It starts the API at `http://localhost:5116`, the unauthenticated local Aspire dashboard at `http://localhost:18888`, and publishes the sample input once. Stop the system with `docker compose --profile app down`; data volumes are retained.
- The standalone dashboard displays telemetry but does not provide the AppHost's resource management features.
- Start PostgreSQL from the repository root with `docker compose up -d postgres`.
- Run the .NET services with `dotnet run --project .\AircraftTurnsPerformance.AppHost\AircraftTurnsPerformance.AppHost.csproj`.
- Build the solution from the repository root with `dotnet build .\AircraftTurnsPerformance.slnx`.
- Run calculation unit tests with `dotnet test .\Tests\AircraftTurnsPerformance.Tests.Unit\AircraftTurnsPerformance.Tests.Unit.csproj`.
- Run end-to-end tests with `dotnet test .\Tests\AircraftTurnsPerformance.Tests.EndToEnd\AircraftTurnsPerformance.Tests.EndToEnd.csproj`. They require PostgreSQL and the API to be running. For the Docker setup, set `AIRCRAFT_TURNS_PERFORMANCE_BASE_URL` to `http://localhost:5116` and `AIRCRAFT_TURNS_CONNECTION_STRING` to `Host=localhost;Port=5432;Database=aircraftTurns;Username=postgres;Password=postgres`. API tests wait up to 30 seconds for the API to accept connections.

## Change Guidelines

- Keep changes focused and follow existing project conventions.
- Add or update focused tests for behavior changes; test domain aggregation separately from PostgreSQL/API integration.
- Preserve the API's `YYYY-MM-DD` date query format and airport-local date-range semantics.

## Coding Guidelines

- Query methods should be named declaratively instead of in the active sense. Favour TurnCount() over GetTurnCount()
- Favour a more functional style when declaring logic
- Favour declarative function collection operations utilising linq over foreach-add
- Use smaller helper method to break up large operations and provide more description
- For tests, use helper methods to keep the main test method descriptive and readable.