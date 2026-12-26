using System.Text.Json;
using ERP.Core.DTOs;
using ERP.Core.Services;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Analytics.Projections;

/// <summary>
/// Deserializes a journal row payload with the exact options the writer used
/// (<see cref="OutboxJson.Options"/>, Stage 31 Крок 3 replay readers). A row
/// whose payload cannot be decoded is logged and skipped — one bad journal
/// row must never abort a replay (ADR 0004 §4: visible, never silent).
/// </summary>
public static class JournalPayloadReader
{
    public static T? Read<T>(OutboxMessageDto row, ILogger logger)
        where T : class
    {
        // Outbox rows never carry an empty payload (the writer rejects nulls),
        // but a corrupted row must not abort a replay (ADR 0004 §4) — and
        // JsonSerializer would throw ArgumentNullException, which the catch
        // below does not cover.
        if (string.IsNullOrEmpty(row.Payload))
        {
            logger.LogWarning(
                "Journal row {RowId} ({Type}): the payload is empty; skipped.",
                row.Id, row.Type);
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(row.Payload, OutboxJson.Options);
        }
        catch (JsonException ex)
        {
            logger.LogWarning(
                ex,
                "Journal row {RowId} ({Type}): the payload could not be deserialized; skipped.",
                row.Id, row.Type);
            return null;
        }
    }
}
