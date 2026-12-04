# Project Instructions

## Architecture

- The .NET solution contains the API, application (including the batch processor), domain, and tests, plus a Vite frontend.
- At startup the API reads `turn-events.json`, orders events by timestamp, and builds completed turns in memory (see README for the pairing rules). The API fails to start if the file is missing or invalid.
- Event times are airport-local wall-clock values; timestamps are not converted to UTC.

## Local Development

- Run the API with `dotnet run --project ./AircraftTurnsPerformance` (`http://localhost:5116`).
- Run the frontend with `cd aircraftturnsperformance.client && npm install && npm run dev` (`http://localhost:5173`).
- Build the solution with `dotnet build ./AircraftTurnsPerformance.slnx`.
- Run all tests with `dotnet test ./AircraftTurnsPerformance.slnx`. End-to-end tests host the API in-process; no external services are needed.

## Change Guidelines

- Keep changes focused and follow existing project conventions.
- Add or update focused tests for behavior changes; test domain aggregation separately from API integration.
- Preserve the API's `YYYY-MM-DD` date query format and airport-local date-range semantics.

## Coding Guidelines

- Query methods should be named declaratively instead of in the active sense. Favour TurnCount() over GetTurnCount()
- Favour a more functional style when declaring logic
- Favour declarative function collection operations utilising linq over foreach-add
- Use smaller helper method to break up large operations and provide more description
- For tests, use helper methods to keep the main test method descriptive and readable.