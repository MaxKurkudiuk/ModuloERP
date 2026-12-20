using System.Text;
using System.Text.Json;
using ERP.Core.Exceptions;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Delivery.Services;

/// <summary>
/// Ukrposhta client (Stage 28 step 2).
/// </summary>
/// <remarks>
/// CONTRACT NOT CONFIRMED: the carrier's documents API could not be checked
/// (no API key, docs unavailable offline), so the payload shapes below are a
/// placeholder kept isolated in this file - replace them once the contract is
/// agreed with Ukrposhta. Everything above the wire (<c>DeliveryService</c>,
/// status mapping, storage) is contract-agnostic and stays unchanged.
/// </remarks>
public interface IUkrposhtaApiService
{
    Task<DeliveryShipmentResult> CreateShipmentAsync(
        DeliveryShipmentRequest request,
        DeliveryApiTarget target,
        CancellationToken cancellationToken = default);

    Task<DeliveryStatusResult> GetStatusAsync(
        string providerShipmentId,
        DeliveryApiTarget target,
        CancellationToken cancellationToken = default);
}

public class UkrposhtaApiService(HttpClient httpClient, ILogger<UkrposhtaApiService> logger)
    : IUkrposhtaApiService
{
    private const string CarrierName = "Укрпошта";

    private readonly HttpClient _httpClient = httpClient;
    private readonly ILogger<UkrposhtaApiService> _logger = logger;

    public async Task<DeliveryShipmentResult> CreateShipmentAsync(
        DeliveryShipmentRequest request,
        DeliveryApiTarget target,
        CancellationToken cancellationToken = default)
    {
        var payload = new
        {
            apiKey = target.ApiKey,
            senderCity = request.SenderCity,
            recipientCity = request.RecipientCity,
            recipientAddress = request.RecipientAddress,
            recipientName = request.RecipientName,
            recipientPhone = request.RecipientPhone,
            weightKg = request.WeightKg,
            cost = request.Cost,
            currency = request.Currency,
            comment = request.Comment,
        };

        var data = await PostAsync("api/v1/shipments", payload, target, cancellationToken);

        var providerShipmentId = ReadString(data, "id");
        var trackingNumber = ReadString(data, "trackingNumber") ?? providerShipmentId;

        if (string.IsNullOrWhiteSpace(trackingNumber))
        {
            throw new DeliveryApiException($"{CarrierName} не повернула номер ТТН у відповіді.");
        }

        return new DeliveryShipmentResult(providerShipmentId, trackingNumber);
    }

    public async Task<DeliveryStatusResult> GetStatusAsync(
        string providerShipmentId,
        DeliveryApiTarget target,
        CancellationToken cancellationToken = default)
    {
        var payload = new { apiKey = target.ApiKey };

        var data = await PostAsync($"api/v1/shipments/{Uri.EscapeDataString(providerShipmentId)}/status",
            payload, target, cancellationToken);

        var rawStatus = ReadString(data, "status");
        var status = DeliveryStatusMapping.Map(rawStatus);

        _logger.LogInformation("{Carrier}: статус документа {DocumentId} - {Raw} → {Status}.",
            CarrierName, providerShipmentId, rawStatus, status);

        return new DeliveryStatusResult(
            status,
            DeliveryStatusMapping.Localize(ReadString(data, "statusDescription"))
                ?? DeliveryStatusMapping.Localize(rawStatus),
            ReadString(data, "city"),
            ReadString(data, "warehouse"),
            ReadDate(data, "occurredAt") ?? DateTime.UtcNow);
    }

    private async Task<JsonElement> PostAsync(
        string path,
        object payload,
        DeliveryApiTarget target,
        CancellationToken cancellationToken)
    {
        using var content = new StringContent(
            JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        HttpResponseMessage response;
        try
        {
            response = await _httpClient.PostAsync(ResolveEndpoint(path, target.EndpointUrl), content, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "{Carrier}: запит {Path} не пройшов.", CarrierName, path);
            throw new DeliveryApiException($"Сервіс {CarrierName} недоступний. Спробуйте пізніше.", ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "{Carrier}: таймаут на запиті {Path}.", CarrierName, path);
            throw new DeliveryApiException($"Час очікування відповіді {CarrierName} вичерпано.", ex);
        }

        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("{Carrier}: відповідь кодом {StatusCode} на {Path}.",
                CarrierName, (int)response.StatusCode, path);
            throw new DeliveryApiException($"{CarrierName} відповіла кодом {(int)response.StatusCode}.");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body);
        }
        catch (JsonException ex)
        {
            throw new DeliveryApiException($"{CarrierName} повернула відповідь у неочікуваному форматі.", ex);
        }

        using (document)
        {
            var root = document.RootElement;
            var success = root.TryGetProperty("success", out var successElement)
                && successElement.ValueKind == JsonValueKind.True;

            if (!success)
            {
                var errors = new List<string>();
                if (root.TryGetProperty("errors", out var errorsElement)
                    && errorsElement.ValueKind == JsonValueKind.Array)
                {
                    foreach (var error in errorsElement.EnumerateArray())
                    {
                        errors.Add(error.ToString());
                    }
                }

                _logger.LogWarning("{Carrier}: відхилено запит {Path}: {Errors}.",
                    CarrierName, path, string.Join("; ", errors));

                throw new DeliveryApiException(errors.Count > 0
                    ? $"{CarrierName} відхилила запит: {string.Join("; ", errors)}"
                    : $"{CarrierName} відхилила запит без пояснення.");
            }

            if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
            {
                throw new DeliveryApiException($"{CarrierName} не повернула даних у відповіді.");
            }

            // Clone: the parsed document is disposed when this method returns.
            return data.Clone();
        }
    }

    /// <summary>
    /// Combines the typed client's BaseAddress with the per-provider endpoint
    /// override: an absolute override wins as the base, otherwise the
    /// configured base is used; the carrier path is always appended.
    /// </summary>
    private Uri ResolveEndpoint(string path, string? endpointUrl)
    {
        Uri baseAddress;
        if (!string.IsNullOrWhiteSpace(endpointUrl))
        {
            var url = endpointUrl.EndsWith('/') ? endpointUrl : endpointUrl + "/";
            baseAddress = new Uri(url);
        }
        else if (_httpClient.BaseAddress is not null)
        {
            baseAddress = _httpClient.BaseAddress;
        }
        else
        {
            throw new DeliveryApiException(
                "Адреса API Укрпошти не налаштована (Delivery:Ukrposhta:BaseUrl).");
        }

        return new Uri(baseAddress, path);
    }

    private static string? ReadString(JsonElement element, string property)
        => element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(property, out var value)
            && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static DateTime? ReadDate(JsonElement element, string property)
    {
        var raw = ReadString(element, property);
        return DateTime.TryParse(raw, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal, out var parsed)
            ? DateTime.SpecifyKind(parsed, DateTimeKind.Utc)
            : null;
    }
}
