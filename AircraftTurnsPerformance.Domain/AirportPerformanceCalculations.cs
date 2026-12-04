using System.Globalization;
using AircraftTurnsPerformance;

namespace AircraftTurnsPerformance.Domain;

internal readonly struct TurnPerformance(IReadOnlyList<AircraftTurn> turns, int targetTurnMinutes)
{
    public AirportTurnPerformance[] Value() =>
        turns.Where(turn => turn.To.HasValue)
            .Select(Performance)
            .ToArray();

    private AirportTurnPerformance Performance(AircraftTurn turn)
    {
        var startTime = turn.From!.Value;
        var departureTime = turn.To!.Value;
        var durationMinutes = (departureTime - startTime).TotalMinutes;
        return new AirportTurnPerformance(
            PerformanceFields.RequiredString(turn.FlightNumber, "flightNumber"),
            PerformanceFields.TurnDateTime(startTime),
            PerformanceFields.TurnDateTime(departureTime),
            durationMinutes,
            targetTurnMinutes,
            durationMinutes <= targetTurnMinutes,
            new OperationPerformance(turn).Value());
    }
}

internal readonly struct DailyPerformance(IReadOnlyList<AircraftTurn> turns, int targetTurnMinutes)
{
    public AirportDailyPerformance[] Value() =>
        turns.GroupBy(turn => DateOnly.FromDateTime(turn.From!.Value))
            .OrderBy(day => day.Key)
            .Select(Performance)
            .ToArray();

    private AirportDailyPerformance Performance(IGrouping<DateOnly, AircraftTurn> day)
    {
        var dayTurns = day.ToArray();
        var durations = new TurnDurations(dayTurns).Value();
        double? average = durations.Length != dayTurns.Length || durations.Length == 0
            ? null
            : durations.Average();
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
        turns.Where(turn => turn.To.HasValue)
            .Select(Duration)
            .ToArray();

    private static double Duration(AircraftTurn turn) =>
        (turn.To!.Value - turn.From!.Value).TotalMinutes;
}

internal readonly struct OperationPerformance(AircraftTurn turn)
{
    public IReadOnlyList<IAirportOperationPerformance> Value() =>
        (turn.Operations ?? [])
            .Where(operation => operation.EventType is not null
                || operation.StartedAt is not null
                || operation.CompletedAt is not null)
            .Select(Performance)
            .ToArray();

    private static AirportOperationPerformance Performance(AircraftTurnOperation operation)
    {
        var eventType = PerformanceFields.RequiredString(operation.EventType, "eventType");
        var startedAt = PerformanceFields.RequiredDateTime(operation.StartedAt, "startedAt");
        var completedAt = PerformanceFields.RequiredDateTime(operation.CompletedAt, "completedAt");
        return new AirportOperationPerformance(
            eventType,
            PerformanceFields.TurnDateTime(startedAt),
            PerformanceFields.TurnDateTime(completedAt),
            (completedAt - startedAt).TotalMinutes);
    }
}

internal static class PerformanceFields
{
    public static DateTime RequiredDateTime(string? value, string fieldName)
    {
        value = RequiredString(value, fieldName);
        if (!DateTime.TryParse(value, CultureInfo.InvariantCulture, out var dateTime))
        {
            throw new InvalidDataException($"Aircraft-turn operation {fieldName} must be a valid ISO date-time.");
        }

        return dateTime;
    }

    public static string RequiredString(string? value, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidDataException($"Aircraft-turn document must have a non-empty string {fieldName}.");
        }

        return value;
    }

    public static string TurnDateTime(DateTime value) =>
        value.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
}
