using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using ERP.Core.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

/// <summary>
/// Stage 32 Крок 5 (cutover parity): local HTTP stand-in for the monolith's
/// catalog endpoint (<c>GET /api/v1/items</c>) that the extracted service's
/// <c>HttpCatalogReader</c> calls through <c>Catalog:BaseUrl</c>.
/// <para>
/// Why a stub instead of the real monolith address: <c>WebApplicationFactory</c>
/// hosts the monolith on an in-memory TestServer that owns no socket, so the
/// parity suite has no real host address to point the reader at. This stub is
/// therefore a pure transport adapter — it answers every request from the SAME
/// <c>core."Items"</c> rows (read live per request) that the monolith's
/// in-process <c>CoreCatalogReader</c> reads, so the parity suite proves both
/// hosts resolve identical ItemName/ItemCode from identical catalog data.
/// </para>
/// <para>
/// Deliberately out of scope (covered elsewhere): authentication — the real
/// <c>ItemsController</c> is <c>[Authorize]</c>d and <c>HttpCatalogReader</c>
/// forwards the caller's bearer token, which
/// <see cref="HttpCatalogReaderDegradationTests"/> pins down, and the
/// endpoint's auth gate is covered by the monolith suites; failure/degradation
/// semantics — also <see cref="HttpCatalogReaderDegradationTests"/>.
/// </para>
/// <remarks>
/// Mirrors the <see cref="DeliveryApiStubServer"/> pattern (HttpListener on a
/// free loopback port, stateless answers). The response shape mirrors
/// <c>ERP.Core.DTOs.CatalogItemDto</c> in its camelCase wire form — the shape
/// <c>HttpCatalogReader</c> deserializes.
/// </remarks>
public sealed class CatalogApiStubServer : IAsyncDisposable
{
    private readonly HttpListener _listener = new();
    private readonly IServiceProvider _rootServices;
    private int _requestCount;

    /// <summary>Base address of the stub (trailing slash), for Catalog:BaseUrl.</summary>
    public string Url { get; private set; } = string.Empty;

    /// <summary>Requests served so far — diagnostics for "why —" failures.</summary>
    public int RequestCount => Volatile.Read(ref _requestCount);

    public CatalogApiStubServer(IServiceProvider rootServices) => _rootServices = rootServices;

    public Task StartAsync()
    {
        var port = GetFreePort();
        _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        _listener.Start();
        Url = $"http://127.0.0.1:{port}/";
        _ = Task.Run(LoopAsync);
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        _listener.Close();
        return ValueTask.CompletedTask;
    }

    private static int GetFreePort()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }

    private async Task LoopAsync()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync();
            }
            catch (Exception)
            {
                return; // listener closed during shutdown
            }

            try
            {
                Interlocked.Increment(ref _requestCount);
                var path = context.Request.Url?.AbsolutePath ?? string.Empty;
                if (!path.Equals("/api/v1/items", StringComparison.OrdinalIgnoreCase))
                {
                    context.Response.StatusCode = 404;
                    context.Response.Close();
                    continue;
                }

                // Live catalog read: the same rows CoreCatalogReader serves.
                // One scope per request keeps the stub thread-safe.
                using var scope = _rootServices.CreateScope();
                var core = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
                var items = await core.Items.AsNoTracking()
                    .OrderBy(i => i.Id)
                    .Select(i => new { id = i.Id, code = i.Code, name = i.Name, basePrice = i.BasePrice })
                    .ToListAsync();

                var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(items));
                context.Response.ContentType = "application/json";
                context.Response.ContentLength64 = bytes.Length;
                await context.Response.OutputStream.WriteAsync(bytes);
                context.Response.Close();
            }
            catch
            {
                try
                {
                    context.Response.StatusCode = 500;
                    context.Response.Close();
                }
                catch
                {
                    // connection already gone; nothing left to do
                }
            }
        }
    }
}
