using System.Globalization;
using System.Text.Json;
using AircraftTurnsPerformance.Domain;

namespace AircraftTurnsPerformance.Services;

public static class TurnEventReader
{
    /// <summary>Reads and validates a JSON array of turn-operation events.</summary>
    /// <param name="input">The stream containing the events.</param>
    /// <param name="cancellationToken">A token for cancelling the input read.</param>
    /// <returns>The parsed events with airport-local timestamps.</returns>
    /// <exception cref="InvalidDataException">The event data has missing fields or invalid local timestamps.</exception>
    /// <exception cref="JsonException">The input is not valid JSON.</exception>
    public static async Task<TurnOperationEvent[]> ReadAsync(Stream input, CancellationToken cancellationToken)
    {
        using var document = await JsonDocument.ParseAsync(input, cancellationToken: cancellationToken);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("Turn events must be a JSON array.");
        }

        return document.RootElement.EnumerateArray().Select(Parse).ToArray();
    }

    private static TurnOperationEvent Parse(JsonElement turnEvent) =>
        new(
            RequiredString(turnEvent, "eventId"),
            RequiredString(turnEvent, "flightNumber"),
            RequiredString(turnEvent, "airportCode"),
            RequiredString(turnEvent, "eventType"),
            RequiredString(turnEvent, "state"),
            EventDateTime(turnEvent));

    private static DateTime EventDateTime(JsonElement turnEvent)
    {
        var value = RequiredString(turnEvent, "eventDateTime");
        if (!DateTime.TryParseExact(
                value,
                "yyyy-MM-dd'T'HH:mm:ss",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var eventDateTime))
        {
            throw new InvalidDataException(
                "Each turn event must have an airport-local eventDateTime in YYYY-MM-DDTHH:MM:SS format.");
        }

        return eventDateTime;
    }

    private static string RequiredString(JsonElement turnEvent, string fieldName)
    {
        if (turnEvent.ValueKind != JsonValueKind.Object
            || !turnEvent.TryGetProperty(fieldName, out var value)
            || value.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(value.GetString()))
        {
            throw new InvalidDataException($"Each turn event must have a non-empty string {fieldName}.");
        }

        return value.GetString()!;
    }
}
