using System.Text.Json;

namespace ERP.Core.Services;

/// <summary>
/// Shared JSON settings for outbox payloads (Stage 23). Web defaults give
/// camelCase property names and case-insensitive reads, so the processor can
/// deserialize a row written by an older deploy without surprises.
/// </summary>
internal static class OutboxJson
{
    public static readonly JsonSerializerOptions Options =
        new(JsonSerializerDefaults.Web);
}
