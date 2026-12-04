# Batch solution: design decisions

## Overall approach

After exploring various options, I settled on a simple batch-processing
approach. The entire dataset is available in file form and is relatively short,
so I focused on handling that.

The solution solves the problem as stated but may not work well for other
scenarios. The implemenation may struggle with processing larger datasets. I've tried to keep coupling fairly low and employed a somewhat
hexagonal-style architecture, which should facilitate change and adaptation to
different contexts.

I opted to keep things lightweight and not store anything in persistent memory.
The dataset is small, so recalculation isn't an issue and there's no user-derived
state. In a more protracted scenario where all the data isn't instantly and
continually available, or where there's a lot of it, it would likely be
necessary to maintain the aggregated set of aircraft turns.

## System architecture

```mermaid
flowchart LR
    Events["turn-events.json"] --> Reader["TurnEventReader"]
    Reader --> Processor["AircraftTurnProcessor"]
    Processor -->|"at API startup"| Turns["BatchAircraftTurns<br/>in-memory repository"]

    Slas["airport-slas.json"] --> AirportFiles["FileAirports"]

    subgraph API["ASP.NET Core API"]
        Controller["AirportsController"]
        AirportTurns["AirportTurns"]
        AllAirports["AirportsPerformance"]
        Controller --> AirportTurns
        Controller --> AllAirports
        AllAirports --> AirportTurns
    end

    Turns --> AirportTurns
    AirportFiles --> AirportTurns
    AirportFiles --> AllAirports
    Dashboard["Dashboard"] <-->|"HTTP / JSON"| Controller
```

## Event handling

The implementation assumes a complete set of described aircraft turns. A turn
with no arrival or departure is not built. The scenario in which this might
occur and its implications were not clear.

The solution doesn't handle situations where turns for the same flight overlap
due to delays. For these types of scenarios, a turn or flight ID in the data
source would be useful.

Operations are paired in chronological order by event type. The source data is
expected to describe operations as sequential, with no gaps or overlaps; the
processor doesn't validate operation intervals.

## How turns are built

`TurnEventReader` parses every event strictly, requiring fields and the exact
`yyyy-MM-dd'T'HH:mm:ss` timestamp format. `AircraftTurnProcessor` then:

1. Removes duplicate `eventId` values, keeps the earliest event, and logs one
   warning listing the ignored duplicates.
2. Groups events by `(flightNumber, airportCode)`.
3. Sorts each group by `eventDateTime`.
4. Walks each group: an `aircraftArrival` opens a turn, the next
   `aircraftDeparture` closes it, and events in between become its operations.
   `STARTED` and `COMPLETED` events are paired per event type.
5. Logs and excludes events that don't form a complete turn. Incomplete turns
   do not absorb the next turn's events.

Events with the same timestamp are ordered departure, then arrival, then
everything else. A turn therefore ends at a departure before anything else at
that instant is considered, so an operation that completes at exactly the
departure time belongs to the next turn, and an operation at the same instant
as an arrival belongs to the turn that arrival starts.

## In-memory batch processing

The solution has no database; turns are built in memory from the input events.
`Process` returns the turns directly and does not write to a database.
The processor and repository share an immutable turn record with required
arrival and departure times and typed operation timestamps; only complete turns
are constructed.

Run the in-memory processor tests with:

```powershell
dotnet test ./Tests/AircraftTurnsPerformance.Tests.Unit/AircraftTurnsPerformance.Tests.Unit.csproj
```

The `AircraftTurnsPerformance` API loads `turn-events.json` (copied next to the
API; override with the `TurnEventsPath` setting) through the batch processor at
startup and serves performance from the complete turns in memory. The API does not
start if the file is missing or invalid.

# Running locally

The API reads its input and airport SLA data from the JSON files included with
the project. It has no database, message broker, or other external service
dependency. The frontend is not hosted by the backend solution.

## Run with Aspire

Requires the .NET 10 SDK. Start the API and Aspire dashboard from the solution
directory:

```bash
dotnet run --project ./AircraftTurnsPerformance.AppHost
```

The dashboard is at `https://localhost:18888`; use the authenticated link
printed at startup. The API uses `http://localhost:5116` by default. Stop
Aspire with `Ctrl+C`.

## Run on the host

Requires the .NET 10 SDK.

If the .NET 10 SDK is not installed, the platform-specific scripts install the
latest .NET 10 SDK per user using Microsoft's official `dotnet-install` script.
Internet access is required; the macOS/Linux script uses Bash and `curl`.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\install-dotnet.ps1
```

```bash
bash ./scripts/install-dotnet.sh
```

The scripts install to `$HOME/.dotnet` by default; set `DOTNET_INSTALL_DIR` to
choose another location. Add the install directory to `PATH` in a new terminal
before running the commands below.

Start the API (listens on `http://localhost:5116`; the `https` launch profile
also enables `https://localhost:7031`):

```bash
dotnet run --project ./AircraftTurnsPerformance
```

## Run in Docker

Requires Docker. Build and start the API from the solution directory:

```bash
docker build -t aircraft-turns-performance .
docker run --rm --name aircraft-turns-performance -p 5116:8080 aircraft-turns-performance
```

The API is then available at `http://localhost:5116`. Stop it with `Ctrl+C`.

## API documentation

Swagger UI is available at `http://localhost:5116/swagger` and the OpenAPI
document at `http://localhost:5116/openapi/v1.json` when running either on the
host or in Docker. Both are exposed without authentication in all environments.

## OpenTelemetry

The API emits traces, metrics, and logs to the
[Aspire dashboard](https://localhost:18888) when hosted by Aspire. Standalone
OTLP export is optional via `OTEL_EXPORTER_OTLP_ENDPOINT`.

## Tests

Requires the .NET 10 SDK. Run all tests with:

```bash
dotnet test ./AircraftTurnsPerformance.slnx
```

The API's `Frontend` CORS policy allows a local client at `http://localhost:5173`.
