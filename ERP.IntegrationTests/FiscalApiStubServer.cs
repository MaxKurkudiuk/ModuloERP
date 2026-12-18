using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace ERP.IntegrationTests;

/// <summary>
/// Local HTTP stub for the ПРРО APIs (Stage 28 step 3). Integration tests
/// must never call the real Checkbox / Вчасно.Каса endpoints, so the fixture
/// points <c>Fiscal:Checkbox:BaseUrl</c> (and Vchasno, if ever activated)
/// here and exercises the real service/serialization/error-mapping code end
/// to end.
/// </summary>
/// <remarks>
/// Stateless like the delivery stub: issue answers always succeed with a
/// fresh <c>RCPT-</c> numbered receipt unless <see cref="RejectIssues"/>
/// flips them to <c>success:false</c>. That keeps it deterministic no matter
/// which test (or background outbox drain from another suite) calls it first -
/// the shared container makes call order unpredictable.
/// </remarks>
public sealed class FiscalApiStubServer : IAsyncDisposable
{
    private readonly HttpListener _listener = new();
    private int _counter;

    public string Url { get; private set; } = string.Empty;

    /// <summary>When true, issue calls answer <c>success:false</c> with an error.</summary>
    public bool RejectIssues { get; set; }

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

            _ = Task.Run(async () =>
            {
                try
                {
                    await HandleAsync(context);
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

    private async Task HandleAsync(HttpListenerContext context)
    {
        // Drain the body so the client sees a clean response; the stub does
        // not inspect the payload (the contracts themselves are unconfirmed).
        using var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8);
        await reader.ReadToEndAsync();

        var json = RejectIssues
            ? """{"success":false,"errors":["Невірний API-ключ."]}"""
            : CreateReceipt();

        var bytes = Encoding.UTF8.GetBytes(json);
        context.Response.ContentType = "application/json";
        context.Response.ContentLength64 = bytes.Length;
        await context.Response.OutputStream.WriteAsync(bytes);
        context.Response.Close();
    }

    private string CreateReceipt()
    {
        var n = Interlocked.Increment(ref _counter);
        return JsonSerializer.Serialize(new
        {
            success = true,
            data = new
            {
                receiptNumber = $"RCPT-{n:D6}",
                fiscalSign = $"SIGN-{n:D6}",
            },
        });
    }
}
