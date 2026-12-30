using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ERP.Gateway.Tests;

/// <summary>
/// A minimal Kestrel downstream on an ephemeral loopback port. Every request
/// is recorded and answered with a JSON description of what reached the
/// downstream: service name, method, path, query, correlation header,
/// authorization header and body.
/// </summary>
internal sealed class FakeDownstream : IAsyncDisposable
{
    private readonly WebApplication _app;

    public string ServiceName { get; }

    public string Address { get; }

    public ConcurrentQueue<ReceivedRequest> Requests { get; }

    private FakeDownstream(
        WebApplication app,
        string serviceName,
        string address,
        ConcurrentQueue<ReceivedRequest> requests)
    {
        _app = app;
        ServiceName = serviceName;
        Address = address;
        Requests = requests;
    }

    public static async Task<FakeDownstream> StartAsync(string serviceName)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();

        var app = builder.Build();
        var requests = new ConcurrentQueue<ReceivedRequest>();

        app.Run(async context =>
        {
            using var reader = new StreamReader(context.Request.Body);
            var body = await reader.ReadToEndAsync();

            var forwardedFor = context.Request.Headers["X-Forwarded-For"].ToString();
            var forwardedProto = context.Request.Headers["X-Forwarded-Proto"].ToString();
            var forwardedHost = context.Request.Headers["X-Forwarded-Host"].ToString();
            requests.Enqueue(new ReceivedRequest(
                context.Request.Method,
                context.Request.Path.Value ?? string.Empty,
                context.Request.QueryString.Value ?? string.Empty,
                context.Request.Headers.Authorization.ToString(),
                context.Request.Headers["X-Correlation-Id"].ToString(),
                body,
                forwardedFor,
                forwardedProto,
                forwardedHost));

            context.Response.ContentType = "application/json";
            await context.Response.WriteAsJsonAsync(new
            {
                service = serviceName,
                method = context.Request.Method,
                path = context.Request.Path.Value,
                query = context.Request.QueryString.Value,
                correlationId = context.Request.Headers["X-Correlation-Id"].ToString(),
                authorization = context.Request.Headers.Authorization.ToString(),
                forwardedFor,
                forwardedProto,
                forwardedHost,
            });
        });

        await app.StartAsync();
        return new FakeDownstream(app, serviceName, ResolveAddress(app), requests);
    }

    private static string ResolveAddress(WebApplication app)
    {
        var server = app.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>();
        var addresses = server.Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>();
        return addresses!.Addresses.First().TrimEnd('/') + "/";
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }

    public sealed record ReceivedRequest(
        string Method,
        string Path,
        string Query,
        string Authorization,
        string CorrelationId,
        string Body,
        string ForwardedFor,
        string ForwardedProto,
        string ForwardedHost);
}

internal static class HttpResponseExtensions
{
    public static async Task<JsonElement> ReadJsonAsync(this HttpResponseMessage response)
    {
        var json = await response.Content.ReadAsStringAsync();
        return JsonDocument.Parse(json).RootElement.Clone();
    }

    public static async Task<JsonElement> ReadJsonAsync(this HttpContent content)
    {
        var json = await content.ReadAsStringAsync();
        return JsonDocument.Parse(json).RootElement.Clone();
    }
}
