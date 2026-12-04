# Batch aircraft turns

The solution has no database; turns are built in memory from the input events.

## In-memory batch processing

`AircraftTurnProcessor` (in the Application project) reads the entire event file, orders events by airport-local `eventDateTime` and removes duplicate `eventId` values, keeping the earliest event and logging each duplicate as an error through `ILogger`. `ProcessAsync` returns the turns directly and does not write to a database.

Completed arrivals and departures define turns separately for each flight and
airport. Consecutive arrivals split the turn at the later arrival; unmatched
arrivals or departures produce turns with a missing boundary. A turn's ID is its
arrival event ID, or its departure event ID if there is no arrival. Operations
belong to half-open intervals `[from, to)` and their start and completion events
are paired FIFO by type. Raw events belonging to each turn are also returned;
events outside a turn with a known start are not assigned to a turn.

Run the in-memory processor tests with:

```powershell
dotnet test ./Tests/AircraftTurnsPerformance.Tests.Unit/AircraftTurnsPerformance.Tests.Unit.csproj
```

The `AircraftTurnsPerformance` API loads `turn-events.json` (copied next to the
API; override with the `TurnEventsPath` setting) through the batch processor on
first request and serves performance from the complete turns in memory.

## Running locally

Requires the .NET 10 SDK and Node.js; the commands work on Windows, macOS and Linux.

Start the API (listens on `http://localhost:5116`; `https://localhost:7031` with the `https` launch profile):

```bash
dotnet run --project ./AircraftTurnsPerformance
```

Start the frontend in a second terminal:

```bash
cd aircraftturnsperformance.client
npm install && npm run dev
```

The frontend runs at `http://localhost:5173`, the only origin the API's CORS
policy (`Frontend`, in `Program.cs`) allows. The Vite port is fixed, so the
command fails rather than moving to another port if 5173 is taken. Set
`API_URL` to proxy to an API on a different address.

The end-to-end tests host the real API in-process. Each test writes its turn events to a temporary file and points `TurnEventsPath` at it, so no database, running server or separate processing step is needed.