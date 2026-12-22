using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using ERP.Messaging.Options;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;

namespace ERP.Messaging.Admin;

/// <summary>
/// Queue monitoring + dead-letter recovery for the admin endpoints (Stage 30
/// Крок 7). Two broker faces are used, each for what it does well:
/// <list type="bullet">
/// <item><description>the RabbitMQ <b>Management HTTP API</b> (<c>http://Host:ManagementPort</c>,
/// authenticated with the same AMQP credentials) for non-destructive reads —
/// the queue list and the set of <c>_error</c> queue names;</description></item>
/// <item><b>AMQP</b> (RabbitMQ.Client) for DLQ message peek / replay / discard,
/// because RabbitMQ queues are FIFO with no random access by message id — a
/// message is located by scanning the error queues with <c>basic.get</c>
/// (auto-ack off, so every peeked message is held and requeued afterwards,
/// keeping the read non-destructive).</description></item>
/// </list>
/// The integration-event envelope <c>MessageId</c> (decoded from the JSON body,
/// falling back to the AMQP <c>MessageId</c> property) is the handle the
/// replay/discard endpoints act on. A replay re-publishes the message to its
/// original consumer queue — derived by stripping the <c>_error</c> suffix —
/// over the default exchange, preserving the broker properties and headers.
/// </summary>
public sealed class MessagingAdminService : IMessagingAdminService
{
    /// <summary>MassTransit's dead-letter queue suffix ({consumer queue}_error).</summary>
    private const string ErrorQueueSuffix = "_error";

    /// <summary>Cap on how many DLQ messages a single peek returns.</summary>
    private const int DlqPeekLimit = 200;

    /// <summary>Cap on the payload preview handed to the UI.</summary>
    private const int PayloadPreviewLimit = 2000;

    private static readonly StringComparison Ordinal = StringComparison.Ordinal;

    private readonly RabbitMqOptions _options;
    private readonly HttpClient _http;

    public MessagingAdminService(IOptions<RabbitMqOptions> options)
    {
        _options = options.Value;
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };

        var credentials = Convert.ToBase64String(
            Encoding.UTF8.GetBytes($"{_options.Username}:{_options.Password}"));
        _http.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Basic", credentials);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<QueueSnapshotDto>> GetQueuesAsync(CancellationToken cancellationToken)
        => GuardAsync(() => FetchQueuesSnapshotAsync(cancellationToken), cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<DlqMessageDto>> GetDlqMessagesAsync(
        string queue, CancellationToken cancellationToken)
        => GuardAsync(() => PeekQueueAsync(queue, cancellationToken), cancellationToken);

    /// <inheritdoc />
    public Task<bool> ReplayAsync(Guid messageId, CancellationToken cancellationToken)
        => GuardAsync(() => ScanErrorQueuesAsync(messageId, replay: true, cancellationToken), cancellationToken);

    /// <inheritdoc />
    public Task<bool> DiscardAsync(Guid messageId, CancellationToken cancellationToken)
        => GuardAsync(() => ScanErrorQueuesAsync(messageId, replay: false, cancellationToken), cancellationToken);

    private async Task<IReadOnlyList<QueueSnapshotDto>> FetchQueuesSnapshotAsync(CancellationToken cancellationToken)
    {
        using var document = await FetchQueuesJsonAsync(cancellationToken);

        var queues = new List<QueueSnapshotDto>();
        foreach (var queue in EnumerateArrays(document))
        {
            var name = ReadString(queue, "name") ?? string.Empty;
            queues.Add(new QueueSnapshotDto
            {
                Name = name,
                IsErrorQueue = name.EndsWith(ErrorQueueSuffix, Ordinal),
                Ready = ReadInt64(queue, "messages_ready"),
                Unacked = ReadInt64(queue, "messages_unacknowledged"),
                Consumers = ReadInt32(queue, "consumers"),
            });
        }
        return queues;
    }

    private async Task<IReadOnlyList<DlqMessageDto>> PeekQueueAsync(
        string queue, CancellationToken cancellationToken)
    {
        await using var connection = await CreateConnectionAsync(cancellationToken);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: cancellationToken);

        var messages = new List<DlqMessageDto>();
        var heldTags = new List<ulong>();
        try
        {
            // auto-ack off: each peeked message is held (unacked) so the listing
            // stays non-destructive; everything held is requeued in the finally.
            while (messages.Count < DlqPeekLimit)
            {
                var result = await channel.BasicGetAsync(queue, autoAck: false, cancellationToken);
                if (result is null)
                    break;

                heldTags.Add(result.DeliveryTag);
                messages.Add(ToDto(result, queue));
            }
        }
        finally
        {
            await RequeueAllAsync(channel, heldTags);
        }

        return messages;
    }

    // --- replay / discard -------------------------------------------------

    private async Task<bool> ScanErrorQueuesAsync(
        Guid messageId, bool replay, CancellationToken cancellationToken)
    {
        var errorQueues = await GetErrorQueueNamesAsync(cancellationToken);
        if (errorQueues.Count == 0)
            return false;

        await using var connection = await CreateConnectionAsync(cancellationToken);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: cancellationToken);

        foreach (var queue in errorQueues)
        {
            var heldTags = new List<ulong>();
            try
            {
                while (true)
                {
                    var result = await channel.BasicGetAsync(queue, autoAck: false, cancellationToken);
                    if (result is null)
                        break;

                    if (ExtractMessageId(result.Body, result.BasicProperties) == messageId)
                    {
                        if (replay)
                            await RepublishAsync(channel, result, queue, cancellationToken);

                        // Remove the target from the DLQ; the finally requeues the
                        // non-target messages held ahead of it.
                        await channel.BasicRejectAsync(result.DeliveryTag, requeue: false, cancellationToken);
                        return true;
                    }

                    heldTags.Add(result.DeliveryTag);
                }
            }
            finally
            {
                await RequeueAllAsync(channel, heldTags);
            }
        }

        return false;
    }

    private static async Task RepublishAsync(
        IChannel channel, BasicGetResult result, string errorQueue, CancellationToken cancellationToken)
    {
        // The consumer queue is the error queue minus the _error suffix; the
        // default exchange ("") routes by queue name as the routing key.
        var consumerQueue = errorQueue.EndsWith(ErrorQueueSuffix, Ordinal)
            ? errorQueue[..^ErrorQueueSuffix.Length]
            : errorQueue;

        var properties = result.BasicProperties is { } source
            ? new BasicProperties(source)   // copy content-type, headers, ids, delivery mode
            : new BasicProperties { DeliveryMode = DeliveryModes.Persistent };

        await channel.BasicPublishAsync(
            exchange: string.Empty,
            routingKey: consumerQueue,
            mandatory: false,
            basicProperties: properties,
            body: result.Body,
            cancellationToken: cancellationToken);
    }

    // --- broker failure guard --------------------------------------------

    /// <summary>
    /// Wraps broker I/O so connectivity problems (Management API HTTP errors
    /// and timeouts, AMQP connection/protocol faults, socket failures) surface
    /// as <see cref="MessagingUnavailableException"/> - the controller maps
    /// those to a 503 with a Ukrainian message instead of a raw 500. A
    /// caller-side cancellation is never wrapped: the token was signalled,
    /// the broker did not fail.
    /// </summary>
    private static async Task<T> GuardAsync<T>(
        Func<Task<T>> operation, CancellationToken cancellationToken)
    {
        try
        {
            return await operation();
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested && IsBrokerFailure(ex))
        {
            throw new MessagingUnavailableException(
                "RabbitMQ broker is unreachable or returned an unexpected response.", ex);
        }
    }

    private static bool IsBrokerFailure(Exception ex)
        => ex is HttpRequestException        // Management API transport / non-success status
            or TaskCanceledException         // HttpClient timeout (not caller cancellation)
            or JsonException                 // malformed Management API payload
            or RabbitMQClientException       // AMQP protocol/channel/auth faults
            or BrokerUnreachableException    // AMQP connection failure
            or SocketException               // raw socket-level failures
            or IOException;                  // raw AMQP stream failures

    // --- Management API --------------------------------------------------

    private async Task<List<string>> GetErrorQueueNamesAsync(CancellationToken cancellationToken)
    {
        using var document = await FetchQueuesJsonAsync(cancellationToken);

        var names = new List<string>();
        foreach (var queue in EnumerateArrays(document))
        {
            var name = ReadString(queue, "name");
            if (name != null && name.EndsWith(ErrorQueueSuffix, Ordinal))
                names.Add(name);
        }
        return names;
    }

    private async Task<JsonDocument> FetchQueuesJsonAsync(CancellationToken cancellationToken)
    {
        var uri = new Uri($"http://{_options.Host}:{_options.ManagementPort}/api/queues/{Uri.EscapeDataString(_options.VirtualHost)}");
        using var response = await _http.GetAsync(uri, cancellationToken);
        response.EnsureSuccessStatusCode();

        var json = await response.Content.ReadAsStringAsync(cancellationToken);
        return JsonDocument.Parse(json);
    }

    // --- AMQP ------------------------------------------------------------

    private async Task<IConnection> CreateConnectionAsync(CancellationToken cancellationToken)
    {
        var factory = new ConnectionFactory
        {
            HostName = _options.Host,
            Port = (ushort)_options.Port,
            VirtualHost = _options.VirtualHost,
            UserName = _options.Username,
            Password = _options.Password,
            ClientProvidedName = "erp-api-messaging-admin",
        };
        return await factory.CreateConnectionAsync(cancellationToken);
    }

    /// <summary>
    /// Requeues every held (unacked) delivery. Called from the finally blocks,
    /// so it deliberately uses <see cref="CancellationToken.None"/>: a client
    /// disconnect must not skip the cleanup (or mask the original exception),
    /// and anything still unacked when the channel closes is requeued by the
    /// broker anyway.
    /// </summary>
    private static async Task RequeueAllAsync(IChannel channel, List<ulong> deliveryTags)
    {
        foreach (var tag in deliveryTags)
            await channel.BasicNackAsync(tag, multiple: false, requeue: true, CancellationToken.None);
    }

    // --- payload / id helpers --------------------------------------------

    private static DlqMessageDto ToDto(BasicGetResult result, string queue)
    {
        var properties = result.BasicProperties;
        DateTime? enqueuedAt = properties?.Timestamp is { } timestamp && timestamp.UnixTime > 0
            ? DateTimeOffset.FromUnixTimeSeconds(timestamp.UnixTime).UtcDateTime
            : null;

        return new DlqMessageDto
        {
            MessageId = ExtractMessageId(result.Body, properties),
            Queue = queue,
            ContentType = properties?.ContentType,
            MessageType = ResolveMessageType(result.Body, properties),
            RoutingKey = result.RoutingKey,
            EnqueuedAt = enqueuedAt,
            PayloadPreview = DecodePayload(result.Body, properties?.ContentType),
        };
    }

    /// <summary>
    /// Resolves the integration-event envelope id. MassTransit wraps
    /// top-level messages in an envelope whose nested <c>message</c> object
    /// carries the contract (its <c>MessageId</c> serialized as
    /// <c>messageId</c>); unwrapped JSON carries the id at the root. The AMQP
    /// <c>MessageId</c> property is the last resort — for MT-wrapped messages
    /// it is the transport envelope id, not the contract's.
    /// </summary>
    private static Guid? ExtractMessageId(ReadOnlyMemory<byte> body, IReadOnlyBasicProperties? properties)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind == JsonValueKind.Object)
            {
                var root = document.RootElement;
                if (root.TryGetProperty("message", out var nested) &&
                    nested.ValueKind == JsonValueKind.Object)
                {
                    root = nested;
                }

                if (TryReadGuid(root, "MessageId", out var direct) ||
                    TryReadGuid(root, "messageId", out direct))
                {
                    return direct;
                }
            }
        }
        catch (JsonException)
        {
            // Not JSON — fall through to the AMQP property.
        }

        return Guid.TryParse(properties?.MessageId, out var amqpId) ? amqpId : null;
    }

    private static bool TryReadGuid(JsonElement element, string property, out Guid value)
    {
        value = default;
        return element.TryGetProperty(property, out var propertyValue) &&
               propertyValue.ValueKind == JsonValueKind.String &&
               Guid.TryParse(propertyValue.GetString(), out value);
    }

    /// <summary>
    /// The message type for the UI: the AMQP <c>Type</c> property when the
    /// producer set it, otherwise MassTransit's envelope <c>messageType</c>
    /// (<c>urn:message:Namespace:Type</c> — prefix stripped).
    /// </summary>
    private static string? ResolveMessageType(ReadOnlyMemory<byte> body, IReadOnlyBasicProperties? properties)
    {
        if (!string.IsNullOrEmpty(properties?.Type))
            return properties.Type;

        const string urnPrefix = "urn:message:";
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind == JsonValueKind.Object &&
                document.RootElement.TryGetProperty("messageType", out var types) &&
                types.ValueKind == JsonValueKind.Array &&
                types.GetArrayLength() > 0 &&
                types[0].ValueKind == JsonValueKind.String)
            {
                var urn = types[0].GetString()!;
                return urn.StartsWith(urnPrefix, Ordinal) ? urn[urnPrefix.Length..] : urn;
            }
        }
        catch (JsonException)
        {
            // Not JSON — no type to resolve.
        }

        return null;
    }

    private static string? DecodePayload(ReadOnlyMemory<byte> body, string? contentType)
    {
        var text = IsTextContent(contentType)
            ? Encoding.UTF8.GetString(body.Span)
            : Convert.ToBase64String(body.ToArray());

        return text.Length > PayloadPreviewLimit
            ? string.Concat(text.AsSpan(0, PayloadPreviewLimit), "…")
            : text;
    }

    private static bool IsTextContent(string? contentType)
        => contentType != null &&
           (contentType.Contains("json", StringComparison.OrdinalIgnoreCase) ||
            contentType.Contains("text", StringComparison.OrdinalIgnoreCase) ||
            contentType.Contains("xml", StringComparison.OrdinalIgnoreCase));

    // --- Management API JSON readers (defensive: fields may be absent) ----

    private static IEnumerable<JsonElement> EnumerateArrays(JsonDocument document)
        => document.RootElement.ValueKind == JsonValueKind.Array
            ? document.RootElement.EnumerateArray()
            : Enumerable.Empty<JsonElement>();

    private static string? ReadString(JsonElement element, string property)
        => element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static long ReadInt64(JsonElement element, string property)
        => element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetInt64()
            : 0;

    private static int ReadInt32(JsonElement element, string property)
        => element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetInt32()
            : 0;
}
