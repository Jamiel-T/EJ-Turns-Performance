using System.Globalization;
using AircraftTurnsPerformance.Domain;

namespace AircraftTurnsPerformance.Contracts;

public sealed class AirportSlaApiContract(IAirport airport)
{
    public string AirportCode { get; } = airport.Code;
    public int TargetTurnMinutes { get; } = airport.Sla;
}

public sealed class AirportPerformanceApiContract(
    DateOnly from, DateOnly to, IReadOnlyList<IAirportPerformance> performance)
{
    public DateOnly From { get; } = from;
    public DateOnly To { get; } = to;
    public IReadOnlyList<AirportSlaPerformanceApiContract> Airports { get; } =
        performance.Select(airport => new AirportSlaPerformanceApiContract(airport)).ToArray();
}

public sealed class AirportSlaPerformanceApiContract(IAirportPerformance performance)
{
    public string AirportCode { get; } = performance.AirportCode;
    public long TurnCount { get; } = performance.TurnCount;
    public double? AverageTurnMinutes { get; } = performance.AverageTurnMinutes;
    public int TurnsMeetingSla { get; } = performance.TurnsMeetingSla;
    public int TurnsMissingSla { get; } = performance.TurnsMissingSla;
    public double SlaCompliancePercentage { get; } = performance.SlaCompliancePercentage;
    public IReadOnlyList<AirportDailyPerformanceApiContract> DailyPerformance { get; } =
        performance.DailyPerformance.Select(day => new AirportDailyPerformanceApiContract(day)).ToArray();
}

public sealed class AirportTurnsSummaryApiContract(IAirportPerformanceSummary summary)
{
    public string AirportCode { get; } = summary.AirportCode;
    public DateOnly From { get; } = summary.From;
    public DateOnly To { get; } = summary.To;
    public long TurnCount { get; } = summary.TurnCount;
    public double? AverageTurnMinutes { get; } = summary.AverageTurnMinutes;
    public int TurnsMeetingSla { get; } = summary.TurnsMeetingSla;
    public int TurnsMissingSla { get; } = summary.TurnsMissingSla;
    public double SlaCompliancePercentage { get; } = summary.SlaCompliancePercentage;
    public IReadOnlyList<AirportDailyPerformanceApiContract> DailyPerformance { get; } =
        summary.DailyPerformance.Select(day => new AirportDailyPerformanceApiContract(day)).ToArray();
    public IReadOnlyList<AirportTurnPerformanceApiContract> Turns { get; } =
        summary.Turns.Select(turn => new AirportTurnPerformanceApiContract(turn)).ToArray();
}

public sealed class AirportDailyPerformanceApiContract(IAirportDailyPerformance performance)
{
    public DateOnly Date { get; } = performance.Date;
    public int TurnCount { get; } = performance.TurnCount;
    public double? AverageTurnMinutes { get; } = performance.AverageTurnMinutes;
    public double SlaCompliancePercentage { get; } = performance.SlaCompliancePercentage;
}

public sealed class AirportTurnPerformanceApiContract(IAirportTurnPerformance performance)
{
    public string FlightNumber { get; } = performance.FlightNumber;
    public string ArrivalDateTime { get; } = AirportApiDateTime.Format(performance.ArrivalDateTime);
    public string DepartureDateTime { get; } = AirportApiDateTime.Format(performance.DepartureDateTime);
    public double TotalTurnMinutes { get; } = performance.TotalTurnMinutes;
    public int SlaTargetMinutes { get; } = performance.SlaTargetMinutes;
    public bool MetSla { get; } = performance.MetSla;
    public IReadOnlyList<AirportOperationPerformanceApiContract> Operations { get; } =
        performance.Operations.Select(operation => new AirportOperationPerformanceApiContract(operation)).ToArray();
}

public sealed class AirportOperationPerformanceApiContract(IAirportOperationPerformance performance)
{
    public string EventType { get; } = performance.EventType;
    public string StartedAt { get; } = AirportApiDateTime.Format(performance.StartedAt);
    public string CompletedAt { get; } = AirportApiDateTime.Format(performance.CompletedAt);
    public double DurationMinutes { get; } = performance.DurationMinutes;
}

internal static class AirportApiDateTime
{
    public static string Format(DateTime value) =>
        value.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
}
