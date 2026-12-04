# Batch aircraft turns

The solution has no database; turns are built in memory from the input events.

## In-memory batch processing

Run the batch processor with the path to a JSON array of turn events:

```powershell
dotnet run --project .\AircraftTurnsPerformance.Batch\AircraftTurnsPerformance.Batch.csproj -- <turn-events.json>
```

It reads the entire file, orders events by airport-local `eventDateTime` and
removes duplicate `eventId` values, keeping the earliest event and reporting
duplicates to standard error. It returns turns as JSON on standard output and
does not write to the database. `AircraftTurnProcessor.ProcessAsync` also returns
the turns directly for in-process callers.

Completed arrivals and departures define turns separately for each flight and
airport. Consecutive arrivals split the turn at the later arrival; unmatched
arrivals or departures produce turns with a missing boundary. A turn's ID is its
arrival event ID, or its departure event ID if there is no arrival. Operations
belong to half-open intervals `[from, to)` and their start and completion events
are paired FIFO by type. Raw events belonging to each turn are also returned;
events outside a turn with a known start are not assigned to a turn.

Run the in-memory processor tests with:

```powershell
dotnet test .\Tests\AircraftTurnsPerformance.Tests.Unit\AircraftTurnsPerformance.Tests.Unit.csproj
```

The `AircraftTurnsPerformance` API loads `turn-events.json` (copied next to the
API; override with the `TurnEventsPath` setting) through the batch processor on
first request and serves performance from the complete turns in memory. Run it
with the AppHost or `dotnet run --project .\AircraftTurnsPerformance`.

The end-to-end tests specify a batch workflow that is not implemented yet.