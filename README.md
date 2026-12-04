# Batch aircraft turns

The solution has no database; turns are built in memory from the input events.

## In-memory batch processing

`AircraftTurnProcessor` (in the Application project) reads the entire event file, orders events by airport-local `eventDateTime` and removes duplicate `eventId` values, keeping the earliest event and logging a single warning that lists the ignored duplicates through `ILogger`. `ProcessAsync` returns the turns directly and does not write to a database.

A turn runs from an arrival to the next departure for the same flight and airport. Events between them are its operations, with start and completion events paired in order by type. An arrival that is followed by another arrival before any departure is an incomplete turn: its events are logged as a warning and a new turn starts at the later arrival. Events with no arrival before them, and a final arrival with no departure, are also logged and produce no turn.

Events with the same timestamp are ordered departure, then arrival, then everything else. A turn therefore ends at a departure before anything else at that instant is considered, so an operation that completes at exactly the departure time belongs to the next turn, and an operation at the same instant as an arrival belongs to the turn that arrival starts.

Run the in-memory processor tests with:

```powershell
dotnet test ./Tests/AircraftTurnsPerformance.Tests.Unit/AircraftTurnsPerformance.Tests.Unit.csproj
```

The `AircraftTurnsPerformance` API loads `turn-events.json` (copied next to the
API; override with the `TurnEventsPath` setting) through the batch processor at
startup and serves performance from the complete turns in memory. The API does not
start if the file is missing or invalid.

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