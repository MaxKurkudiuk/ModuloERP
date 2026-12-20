using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace ERP.IntegrationTests;

/// <summary>
/// Local HTTP stub for the carrier APIs (Stage 28 step 2). Integration tests
/// must never call the real Nova Poshta / Ukrposhta endpoints, so the fixture
/// points <c>Delivery:&lt;Carrier&gt;:BaseUrl</c> at two loopback
/// <see cref="HttpListener"/>s and exercises the real service/serialization/
/// error-mapping code end to end.
/// </summary>
/// <remarks>
/// Responses are stateless (no queued scripts): create answers always succeed
/// with a fresh <c>NP-</c>/<c>UK-</c> prefixed document number, status polls
/// always report <see cref="NovaPoshtaStatusText"/>/<see cref="UkrposhtaStatusText"/>,
/// and <see cref="RejectCreates"/> flips creates to <c>success:false</c>.
/// That keeps the stub deterministic no matter which test (or background
/// sync-all sweep) calls it first - the shared container makes call order
/// unpredictable.
/// </remarks>
public sealed class DeliveryApiStubServer : IAsyncDisposable
{
    private readonly HttpListener _novaPoshta = new();
    private readonly HttpListener _ukrposhta = new();
    private int _npCounter;
    private int _ukCounter;

    public string NovaPoshtaUrl { get; private set; } = string.Empty;
    public string UkrposhtaUrl { get; private set; } = string.Empty;

    /// <summary>Raw status text status polls report; mapped by the client.</summary>
    public string NovaPoshtaStatusText { get; set; } = "accepted";
    public string UkrposhtaStatusText { get; set; } = "accept";

    /// <summary>When true, create calls answer <c>success:false</c> with an error.</summary>
    public bool RejectCreates { get; set; }

    /// <summary>When true, status polls answer <c>success:false</c> with an error.</summary>
    public bool RejectStatusPolls { get; set; }

    public Task StartAsync()
    {
        var npPort = GetFreePort();
        var ukPort = GetFreePort();
        while (ukPort == npPort)
        {
            ukPort = GetFreePort();
        }

        _novaPoshta.Prefixes.Add($"http://127.0.0.1:{npPort}/");
        _ukrposhta.Prefixes.Add($"http://127.0.0.1:{ukPort}/");
        _novaPoshta.Start();
        _ukrposhta.Start();

        NovaPoshtaUrl = $"http://127.0.0.1:{npPort}/";
        UkrposhtaUrl = $"http://127.0.0.1:{ukPort}/";

        _ = Task.Run(() => LoopAsync(_novaPoshta, HandleNovaPoshtaAsync));
        _ = Task.Run(() => LoopAsync(_ukrposhta, HandleUkrposhtaAsync));

        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        _novaPoshta.Close();
        _ukrposhta.Close();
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

    private static async Task LoopAsync(
        HttpListener listener,
        Func<HttpListenerContext, Task> handler)
    {
        while (listener.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await listener.GetContextAsync();
            }
            catch (Exception)
            {
                return; // listener closed during shutdown
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    await handler(context);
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
            });
        }
    }

    private async Task HandleNovaPoshtaAsync(HttpListenerContext context)
    {
        using var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8);
        var body = await reader.ReadToEndAsync();

        string json;
        try
        {
            using var document = JsonDocument.Parse(body);
            var method = document.RootElement.TryGetProperty("calledMethod", out var called)
                ? called.GetString()
                : null;

            json = method switch
            {
                "create" => RejectCreates
                    ? """{"success":false,"errors":["Невірний API-ключ."]}"""
                    : CreateNpDocument(),
                "getStatusDocuments" => RejectStatusPolls
                    ? """{"success":false,"errors":["Сервіс статусів тимчасово недоступний."]}"""
                    : NpStatusDocument(),
                _ => """{"success":false,"errors":["Невідомий метод."]}""",
            };
        }
        catch (JsonException)
        {
            json = """{"success":false,"errors":["Некоректний запит."]}""";
        }

        await WriteJsonAsync(context, json);
    }

    private async Task HandleUkrposhtaAsync(HttpListenerContext context)
    {
        // Drain the body so the client sees a clean response; the stub does
        // not inspect the payload (the contract itself is unconfirmed).
        using var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8);
        await reader.ReadToEndAsync();

        var path = context.Request.Url?.AbsolutePath ?? string.Empty;
        var json = path.EndsWith("/status", StringComparison.OrdinalIgnoreCase)
            ? RejectStatusPolls
                ? """{"success":false,"errors":["Сервіс статусів тимчасово недоступний."]}"""
                : UkStatusDocument()
            : RejectCreates
                ? """{"success":false,"errors":["Невірний API-ключ."]}"""
                : CreateUkDocument();

        await WriteJsonAsync(context, json);
    }

    private string CreateNpDocument()
    {
        var n = Interlocked.Increment(ref _npCounter);
        return JsonSerializer.Serialize(new
        {
            success = true,
            data = new[]
            {
                new { Ref = $"NP-REF-{n:D6}", IntDocNumber = $"NP-{n:D6}" },
            },
        });
    }

    private string NpStatusDocument() => JsonSerializer.Serialize(new
    {
        success = true,
        data = new[]
        {
            new
            {
                StateName = NovaPoshtaStatusText,
                DateTime = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss"),
                EventLocation = "м. Львів",
                ShortAddress = "вул. Городоцька, 243",
            },
        },
    });

    private string CreateUkDocument()
    {
        var n = Interlocked.Increment(ref _ukCounter);
        return JsonSerializer.Serialize(new
        {
            success = true,
            data = new { id = $"UK-{n:D6}", trackingNumber = $"UK-{n:D6}" },
        });
    }

    private string UkStatusDocument() => JsonSerializer.Serialize(new
    {
        success = true,
        data = new
        {
            status = UkrposhtaStatusText,
            statusDescription = "Статус із заглушки",
            city = "м. Київ",
            warehouse = "відділення 01005",
            occurredAt = DateTime.UtcNow,
        },
    });

    private static async Task WriteJsonAsync(HttpListenerContext context, string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        context.Response.ContentType = "application/json";
        context.Response.ContentLength64 = bytes.Length;
        await context.Response.OutputStream.WriteAsync(bytes);
        context.Response.Close();
    }
}
