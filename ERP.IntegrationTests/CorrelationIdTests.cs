using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Contracts.Core;
using ERP.Core.Data;
using ERP.Core.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

// Stage 31 Крок 6: X-Correlation-Id propagation. CorrelationIdMiddleware
// echoes the client id (or generates a fresh GUID when the header is absent,
// oversized, or outside the ^[A-Za-z0-9._-]{1,128}$ allowlist) and parks it
// in CorrelationContext, which EventPublisher stamps onto every integration
// event it journals — so the request id must reach core."OutboxMessages".
//
// Note on the ambient-null case: the middleware always establishes a
// non-null id for an HTTP request (it generates one when absent), so a
// request-originated fact is never journed without a correlation id — the
// null-ambient semantics (background publishes) are covered at unit level
// by EventPublisherCorrelationTests.
[Collection("integration")]
public class CorrelationIdTests(TestFixture fixture)
{
    private const string HeaderName = "X-Correlation-Id";

    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task CorrelationId_Echoed_On_Response()
    {
        // The middleware runs before authentication: even the 401 of the
        // anonymous [Authorize] route carries the echoed id.
        var client = _fixture.Client;
        client.DefaultRequestHeaders.Authorization = null;

        var request = new HttpRequestMessage(HttpMethod.Get, "/api/items");
        request.Headers.Add(HeaderName, "corr-test-123");

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.True(response.Headers.TryGetValues(HeaderName, out var values));
        Assert.Equal("corr-test-123", Assert.Single(values));
    }

    [Fact]
    public async Task CorrelationId_Generated_When_Absent()
    {
        var client = _fixture.Client;
        client.DefaultRequestHeaders.Authorization = null;

        var response = await client.GetAsync("/api/items");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.True(response.Headers.TryGetValues(HeaderName, out var values));
        var echoed = Assert.Single(values);
        Assert.False(string.IsNullOrWhiteSpace(echoed));
        Assert.True(Guid.TryParse(echoed, out _), $"Expected a generated GUID, got '{echoed}'.");
    }

    [Fact]
    public async Task Oversized_CorrelationId_Regenerated()
    {
        // >128 characters: the raw value is rejected and a fresh GUID is
        // echoed instead (the length cap bounds log bloat).
        var client = _fixture.Client;
        client.DefaultRequestHeaders.Authorization = null;

        var oversized = new string('a', 200);
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/items");
        request.Headers.Add(HeaderName, oversized);

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.True(response.Headers.TryGetValues(HeaderName, out var values));
        var echoed = Assert.Single(values);
        Assert.NotEqual(oversized, echoed);
        Assert.True(Guid.TryParse(echoed, out _), $"Expected a generated GUID, got '{echoed}'.");
    }

    [Theory]
    [InlineData("corr test!")]      // space + '!' — outside the allowlist
    [InlineData("corr<test>")]      // angle brackets
    [InlineData("corr;drop--table")] // SQL-ish noise
    public async Task Invalid_Charset_CorrelationId_Regenerated(string raw)
    {
        // The allowlist rejects everything but [A-Za-z0-9._-] (log-injection
        // hardening — zero-width/control characters fail the same regex):
        // a fresh GUID is echoed, never the raw value. Transport-safe ASCII
        // values only — Kestrel/HttpClient may refuse non-header-safe
        // characters before the middleware ever sees them.
        var client = _fixture.Client;
        client.DefaultRequestHeaders.Authorization = null;

        var request = new HttpRequestMessage(HttpMethod.Get, "/api/items");
        request.Headers.Add(HeaderName, raw);

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.True(response.Headers.TryGetValues(HeaderName, out var values));
        var echoed = Assert.Single(values);
        Assert.NotEqual(raw.Trim(), echoed);
        Assert.True(Guid.TryParse(echoed, out _), $"Expected a generated GUID, got '{echoed}'.");
    }

    [Fact]
    public async Task CorrelationId_Stamped_Into_Journaled_Event()
    {
        // The catalog write path publishes ItemChangedIntegrationEvent
        // through IEventPublisher inside the request (ItemsController has no
        // PUT — create is the publisher call-site), so the ambient id from
        // the X-Correlation-Id header must land in the journaled payload.
        // Delta style: the row is matched by the unique item code, newest
        // first — never an absolute count.
        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsManagerAsync(_fixture, client);

        var code = $"SKU-CORR-{ReadModelTestSupport.NewTag()}";
        var response = await PostItemAsync(client, code, headerValue: "corr-item-1");
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var payload = await ReadNewestItemChangedPayloadAsync(code);
        Assert.NotNull(payload);
        Assert.Equal("corr-item-1", payload!.CorrelationId);

        await DeleteJournaledRowsAsync(code);
    }

    [Fact]
    public async Task CorrelationId_StampedGeneratedGuid_When_Header_Absent()
    {
        // Counterpart of the null case: without a client header the
        // middleware still establishes an ambient id (a fresh GUID), so the
        // journaled event carries that generated id — the id reaches the
        // message, not just the response header.
        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsManagerAsync(_fixture, client);

        var code = $"SKU-CORR-{ReadModelTestSupport.NewTag()}";
        var response = await PostItemAsync(client, code, headerValue: null);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var payload = await ReadNewestItemChangedPayloadAsync(code);
        Assert.NotNull(payload);
        Assert.False(string.IsNullOrWhiteSpace(payload!.CorrelationId));
        Assert.True(Guid.TryParse(payload.CorrelationId, out _),
            $"Expected a generated GUID, got '{payload.CorrelationId}'.");

        await DeleteJournaledRowsAsync(code);
    }

    private async Task<HttpResponseMessage> PostItemAsync(
        HttpClient client, string code, string? headerValue)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/items")
        {
            Content = JsonContent.Create(new { code, name = $"Товар {code}", basePrice = 10m }),
        };
        if (headerValue is not null)
        {
            request.Headers.Add(HeaderName, headerValue);
        }

        return await client.SendAsync(request);
    }

    /// <summary>
    /// The newest ItemChangedIntegrationEvent journal row for the unique item
    /// code, deserialized with the journal's own settings (OutboxJson — the
    /// sanctioned journal-replay reader format). Null when no row matches.
    /// </summary>
    private async Task<ItemChangedIntegrationEvent?> ReadNewestItemChangedPayloadAsync(string code)
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
        var row = await db.OutboxMessages
            .AsNoTracking()
            .Where(m => m.Type == typeof(ItemChangedIntegrationEvent).FullName
                && m.Payload.Contains(code))
            .OrderByDescending(m => m.OccurredAt)
            .ThenByDescending(m => m.Id)
            .FirstOrDefaultAsync();

        return row is null
            ? null
            : JsonSerializer.Deserialize<ItemChangedIntegrationEvent>(row.Payload, OutboxJson.Options);
    }

    // The fixture's drain handler already delivered the row by the time the
    // POST returned; remove the test's own rows to keep the shared journal
    // clean (the OutboxEnqueueTests cleanup pattern).
    private async Task DeleteJournaledRowsAsync(string code)
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
        await db.OutboxMessages
            .Where(m => m.Payload.Contains(code))
            .ExecuteDeleteAsync();
    }
}
