extern alias inventorysvc;

using System.Net;
using ERP.Contracts.Core;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using HttpCatalogReader = inventorysvc::ERP.Services.Inventory.Catalog.HttpCatalogReader;

namespace ERP.IntegrationTests;

/// <summary>
/// Stage 32 Крок 2 (test plan: InventoryReadQueryTests — "HTTP-стаб
/// ICatalogReader"): <c>HttpCatalogReader</c> reads item codes/names from the
/// monolith over HTTP. Any failure — transport error, timeout, non-success
/// status, malformed body — must degrade to an empty catalog so callers fall
/// back to their "—" display values, never propagate a 500. The caller's
/// bearer token is forwarded when a request context exists; an empty id list
/// never hits the network.
/// <para>
/// Pure unit tests with a stub <see cref="HttpMessageHandler"/>: no database,
/// no broker, no host. The production reader (with its Polly
/// timeout/retry/circuit-breaker pipeline) is the class under test — only its
/// transport is stubbed.
/// </para>
/// </summary>
[Collection("integration")]
public class HttpCatalogReaderDegradationTests
{
    private const string BaseUrl = "http://catalog.test/";

    /// <summary>Records the request and answers (or throws) via the stub.</summary>
    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        public int CallCount { get; private set; }
        public HttpRequestMessage? LastRequest { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            LastRequest = request;
            return Task.FromResult(responder(request));
        }
    }

    private sealed class StubHttpContextAccessor(HttpContext? context) : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; } = context;
    }

    private static HttpCatalogReader BuildReader(
        StubHandler handler, HttpContext? context = null)
        => new(
            new HttpClient(handler) { BaseAddress = new Uri(BaseUrl) },
            new StubHttpContextAccessor(context),
            NullLogger<HttpCatalogReader>.Instance);

    private static HttpResponseMessage Json(string body)
        => new(HttpStatusCode.OK)
        {
            Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json"),
        };

    private const string TwoItemsJson = """
        [
          { "id": 1, "code": "SKU-1", "name": "Товар один", "basePrice": 10.5 },
          { "id": 2, "code": "SKU-2", "name": "Товар два", "basePrice": 20 }
        ]
        """;

    [Fact]
    public async Task Success_MapsSnapshotsAndFiltersToRequestedIds()
    {
        var handler = new StubHandler(_ => Json(TwoItemsJson));
        var reader = BuildReader(handler);

        var items = await reader.GetItemsAsync([1, 2, 3]);

        Assert.Equal(2, items.Count); // id 3 absent from the response
        Assert.Equal(1, items[0].Id);
        Assert.Equal("SKU-1", items[0].Code);
        Assert.Equal("Товар один", items[0].Name);
        Assert.Equal(10.5m, items[0].BasePrice);
        Assert.Equal(2, items[1].Id);

        Assert.Equal(1, handler.CallCount);
        Assert.Equal(new Uri(BaseUrl + "api/v1/items"), handler.LastRequest!.RequestUri);
        Assert.Equal(HttpMethod.Get, handler.LastRequest.Method);
    }

    [Fact]
    public async Task GetItemAsync_UnknownId_ReturnsNull()
    {
        var handler = new StubHandler(_ => Json(TwoItemsJson));
        var reader = BuildReader(handler);

        var item = await reader.GetItemAsync(99);

        Assert.Null(item);
    }

    [Fact]
    public async Task GetItemAsync_KnownId_ReturnsSnapshot()
    {
        var handler = new StubHandler(_ => Json(TwoItemsJson));
        var reader = BuildReader(handler);

        var item = await reader.GetItemAsync(2);

        Assert.NotNull(item);
        Assert.Equal("SKU-2", item!.Code);
    }

    [Fact]
    public async Task EmptyIds_SkipsTheHttpCall()
    {
        var handler = new StubHandler(_ => Json(TwoItemsJson));
        var reader = BuildReader(handler);

        var items = await reader.GetItemsAsync([]);

        Assert.Empty(items);
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task DuplicateIds_AreDeduplicated()
    {
        var handler = new StubHandler(_ => Json(TwoItemsJson));
        var reader = BuildReader(handler);

        var items = await reader.GetItemsAsync([1, 1, 2]);

        Assert.Equal(2, items.Count);
    }

    [Fact]
    public async Task TransportFailure_DegradesToEmptyCatalog()
    {
        var handler = new StubHandler(_ => throw new HttpRequestException("connection refused"));
        var reader = BuildReader(handler);

        var items = await reader.GetItemsAsync([1, 2]);
        var item = await reader.GetItemAsync(1);

        Assert.Empty(items);
        Assert.Null(item);
        Assert.Equal(2, handler.CallCount); // both calls attempted, neither threw
    }

    [Fact]
    public async Task Timeout_DegradesToEmptyCatalog()
    {
        // A timeout surfaces as TaskCanceledException while the caller's own
        // token is still untouched — the reader must swallow it, not crash.
        var handler = new StubHandler(_ => throw new TaskCanceledException("timeout"));
        var reader = BuildReader(handler);

        var items = await reader.GetItemsAsync([1]);

        Assert.Empty(items);
    }

    [Fact]
    public async Task CallerCancellation_Propagates()
    {
        // The catch filter excludes a cancelled caller token: client
        // disconnect must not be masked as a catalog degradation.
        var handler = new StubHandler(_ => Json(TwoItemsJson));
        var reader = BuildReader(handler);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => reader.GetItemsAsync([1], cts.Token));
    }

    [Fact]
    public async Task NonSuccessStatus_DegradesToEmptyCatalog()
    {
        var handler = new StubHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.InternalServerError));
        var reader = BuildReader(handler);

        var items = await reader.GetItemsAsync([1]);

        Assert.Empty(items);
    }

    [Fact]
    public async Task NullBody_DegradesToEmptyCatalog()
    {
        var handler = new StubHandler(_ => Json("null"));
        var reader = BuildReader(handler);

        var items = await reader.GetItemsAsync([1]);

        Assert.Empty(items);
    }

    [Fact]
    public async Task MalformedJson_DegradesToEmptyCatalog()
    {
        var handler = new StubHandler(_ => Json("not-json"));
        var reader = BuildReader(handler);

        var items = await reader.GetItemsAsync([1]);

        Assert.Empty(items);
    }

    [Fact]
    public async Task ForwardsCallerAuthorizationHeader_WhenContextExists()
    {
        var handler = new StubHandler(_ => Json(TwoItemsJson));
        var context = new DefaultHttpContext();
        context.Request.Headers.Authorization = "Bearer test-token";
        var reader = BuildReader(handler, context);

        await reader.GetItemsAsync([1]);

        Assert.Equal(
            "Bearer test-token",
            handler.LastRequest!.Headers.Authorization?.ToString());
    }

    [Fact]
    public async Task WorksWithoutHttpContext_AndSendsNoAuthorization()
    {
        var handler = new StubHandler(_ => Json(TwoItemsJson));
        var reader = BuildReader(handler); // accessor without a context

        var items = await reader.GetItemsAsync([1]);

        Assert.Single(items);
        Assert.Null(handler.LastRequest!.Headers.Authorization);
    }
}