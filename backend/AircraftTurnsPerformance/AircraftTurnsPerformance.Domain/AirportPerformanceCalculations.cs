namespace AircraftTurnsPerformance.Domain;

internal readonly struct TurnPerformance(IReadOnlyList<AircraftTurn> turns, int targetTurnMinutes)
{
    public AirportTurnPerformance[] Value() =>
        turns.Select(Performance)
            .ToArray();

    private AirportTurnPerformance Performance(AircraftTurn turn)
    {
        var startTime = turn.Arrival;
        var departureTime = turn.Departure;
        var durationMinutes = (departureTime - startTime).TotalMinutes;
        return new AirportTurnPerformance(
            turn.FlightNumber,
            startTime,
            departureTime,
            durationMinutes,
            targetTurnMinutes,
            durationMinutes <= targetTurnMinutes,
            new OperationPerformance(turn).Value());
    }
}

internal readonly struct DailyPerformance(IReadOnlyList<AircraftTurn> turns, int targetTurnMinutes)
{
    public AirportDailyPerformance[] Value() =>
        turns.GroupBy(turn => DateOnly.FromDateTime(turn.Arrival))
            .OrderBy(day => day.Key)
            .Select(Performance)
            .ToArray();

    private AirportDailyPerformance Performance(IGrouping<DateOnly, AircraftTurn> day)
    {
        var dayTurns = day.ToArray();
        var durations = new TurnDurations(dayTurns).Value();
        var average = durations.Average();
        var meeting = durations.Count(MeetsSla);
        return new AirportDailyPerformance(
            day.Key,
            dayTurns.Length,
            average,
            meeting / (double)dayTurns.Length * 100);
    }

    private bool MeetsSla(double duration) => duration <= targetTurnMinutes;
}

internal readonly struct TurnDurations(IReadOnlyList<AircraftTurn> turns)
{
    public double[] Value() =>
        turns.Select(Duration)
            .ToArray();

    private static double Duration(AircraftTurn turn) =>
        (turn.Departure - turn.Arrival).TotalMinutes;
}

internal readonly struct OperationPerformance(AircraftTurn turn)
{
    public IReadOnlyList<IAirportOperationPerformance> Value() =>
        turn.Operations
            .Select(Performance)
            .ToArray();

    private static AirportOperationPerformance Performance(AircraftTurnOperation operation)
    {
        var eventType = operation.EventType;
        var startedAt = operation.StartedAt;
        var completedAt = operation.CompletedAt;
        return new AirportOperationPerformance(
            eventType,
            startedAt,
            completedAt,
            (completedAt - startedAt).TotalMinutes);
    }
}

