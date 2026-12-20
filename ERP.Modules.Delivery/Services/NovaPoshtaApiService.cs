using System.Globalization;
using System.Text;
using System.Text.Json;
using ERP.Core.Exceptions;
using ERP.Modules.Delivery.Enums;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Delivery.Services;

/// <summary>
/// Nova Poshta client (Stage 28 step 2): the v2.0 JSON API at
/// <c>https://api.novaposhta.ua/v2.0/json/</c>. Every call is a POST with the
/// <c>apiKey</c>/<c>modelName</c>/<c>calledMethod</c>/<c>methodProperties</c>
/// envelope; the answer is <c>{ success, data[], errors[] }</c>.
/// </summary>
public interface INovaPoshtaApiService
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

public class NovaPoshtaApiService(HttpClient httpClient, ILogger<NovaPoshtaApiService> logger)
    : INovaPoshtaApiService
{
    private const string ModelName = "TrackingDocument";
    private const string CarrierName = "Нова Пошта";

    private readonly HttpClient _httpClient = httpClient;
    private readonly ILogger<NovaPoshtaApiService> _logger = logger;

    public async Task<DeliveryShipmentResult> CreateShipmentAsync(
        DeliveryShipmentRequest request,
        DeliveryApiTarget target,
        CancellationToken cancellationToken = default)
    {
        var methodProperties = new Dictionary<string, object>
        {
            ["Cost"] = request.Cost.ToString("0.00", CultureInfo.InvariantCulture),
            ["Weight"] = request.WeightKg.ToString("0.000", CultureInfo.InvariantCulture),
            ["ServiceType"] = "WarehouseWarehouse",
            ["SeatsQuantity"] = "1",
            ["SenderCityName"] = request.SenderCity,
            ["RecipientCityName"] = request.RecipientCity,
            ["RecipientAddress"] = request.RecipientAddress,
            ["RecipientName"] = request.RecipientName,
            ["RecipientPhone"] = request.RecipientPhone,
        };

        if (!string.IsNullOrWhiteSpace(request.Comment))
        {
            methodProperties["Comment"] = request.Comment;
        }

        var data = await PostAsync("create", methodProperties, target, cancellationToken);
        var document = data.EnumerateArray().FirstOrDefault();

        var providerShipmentId = ReadString(document, "Ref");
        var trackingNumber = ReadString(document, "IntDocNumber") ?? providerShipmentId;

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
        var methodProperties = new Dictionary<string, object>
        {
            ["Documents"] = new[]
            {
                new Dictionary<string, object>
                {
                    ["DocumentNumber"] = providerShipmentId,
                    ["Phase"] = "Status",
                },
            },
        };

        var data = await PostAsync("getStatusDocuments", methodProperties, target, cancellationToken);
        var report = data.EnumerateArray().FirstOrDefault();

        var rawStatus = ReadString(report, "StateName") ?? ReadString(report, "Status");
        var status = DeliveryStatusMapping.Map(rawStatus);

        _logger.LogInformation("{Carrier}: статус документа {DocumentId} - {Raw} → {Status}.",
            CarrierName, providerShipmentId, rawStatus, status);

        return new DeliveryStatusResult(
            status,
            DeliveryStatusMapping.Localize(rawStatus),
            ReadString(report, "City") ?? ReadString(report, "EventLocation"),
            ReadString(report, "ShortAddress"),
            ReadDate(report, "DateTime") ?? DateTime.UtcNow);
    }

    private async Task<JsonElement> PostAsync(
        string calledMethod,
        object methodProperties,
        DeliveryApiTarget target,
        CancellationToken cancellationToken)
    {
        var payload = new
        {
            apiKey = target.ApiKey,
            modelName = ModelName,
            calledMethod,
            methodProperties,
        };

        using var content = new StringContent(
            JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        HttpResponseMessage response;
        try
        {
            response = await _httpClient.PostAsync(ResolveEndpoint(target.EndpointUrl), content, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "{Carrier}: запит {Method} не пройшов.", CarrierName, calledMethod);
            throw new DeliveryApiException($"Сервіс {CarrierName} недоступний. Спробуйте пізніше.", ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "{Carrier}: таймаут на запиті {Method}.", CarrierName, calledMethod);
            throw new DeliveryApiException($"Час очікування відповіді {CarrierName} вичерпано.", ex);
        }

        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("{Carrier}: відповідь кодом {StatusCode} на {Method}.",
                CarrierName, (int)response.StatusCode, calledMethod);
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

                _logger.LogWarning("{Carrier}: відхилено запит {Method}: {Errors}.",
                    CarrierName, calledMethod, string.Join("; ", errors));

                throw new DeliveryApiException(errors.Count > 0
                    ? $"{CarrierName} відхилила запит: {string.Join("; ", errors)}"
                    : $"{CarrierName} відхилила запит без пояснення.");
            }

            if (!root.TryGetProperty("data", out var data)
                || data.ValueKind != JsonValueKind.Array
                || data.GetArrayLength() == 0)
            {
                throw new DeliveryApiException($"{CarrierName} не повернула жодного документа у відповіді.");
            }

            // Clone: the parsed document is disposed when this method returns.
            return data.Clone();
        }
    }

    private string? ResolveEndpoint(string? endpointUrl)
    {
        if (!string.IsNullOrWhiteSpace(endpointUrl))
        {
            return endpointUrl;
        }

        if (_httpClient.BaseAddress is null)
        {
            throw new DeliveryApiException(
                "Адреса API Нової Пошти не налаштована (Delivery:NovaPoshta:BaseUrl).");
        }

        return null; // typed client BaseAddress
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
        return DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed)
            ? DateTime.SpecifyKind(parsed, DateTimeKind.Utc)
            : null;
    }
}
