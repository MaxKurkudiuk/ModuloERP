using System.Text.Json;

namespace ERP.Core.Services;

/// <summary>
/// Shared JSON settings for outbox payloads (Stage 23). Web defaults give
/// camelCase property names and case-insensitive reads, so the processor can
/// deserialize a row written by an older deploy without surprises. Public
/// since Stage 31 Крок 3: journal-replay readers (<see cref="Messaging.IIntegrationEventJournal"/>
/// consumers) must deserialize payloads with the exact same options.
/// </summary>
public static class OutboxJson
{
    public static readonly JsonSerializerOptions Options =
        new(JsonSerializerDefaults.Web);
}
