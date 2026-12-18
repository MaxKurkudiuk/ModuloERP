using System.Globalization;
using System.Text;
using System.Text.Json;
using ERP.Core.Exceptions;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Finance.Services;

/// <summary>
/// Checkbox ПРРО client (Stage 28 step 3): a single-endpoint JSON API - every
/// call is a POST with the receipt payload; the answer is
/// <c>{ success, data, errors[] }</c>.
/// </summary>
/// <remarks>
/// CONTRACT NOT CONFIRMED: the provider's API could not be checked (no API key,
/// docs unavailable offline), so the payload shapes below are a placeholder kept
/// isolated in this file - replace them once the contract is agreed with
/// Checkbox. Everything above the wire (<c>FiscalService</c>, storage) is
/// contract-agnostic and stays unchanged.
/// </remarks>
public class CheckboxFiscalService(HttpClient httpClient, ILogger<CheckboxFiscalService> logger)
    : IFiscalProviderService
{
    private const string ProviderName = "Checkbox";

    private readonly HttpClient _httpClient = httpClient;
    private readonly ILogger<CheckboxFiscalService> _logger = logger;

    public async Task<FiscalReceiptResult> IssueAsync(
        FiscalReceiptRequest request,
        FiscalApiTarget target,
        CancellationToken cancellationToken = default)
    {
        var payload = new
        {
            apiKey = target.ApiKey,
            orderId = request.OrderId,
            amount = request.Amount.ToString("0.00", CultureInfo.InvariantCulture),
            currency = request.Currency,
            customerName = request.CustomerName,
            issuedAt = request.IssuedAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        };

        var data = await PostAsync(payload, target, cancellationToken);

        var receiptNumber = ReadString(data, "receiptNumber");
        var fiscalSign = ReadString(data, "fiscalSign");

        if (string.IsNullOrWhiteSpace(receiptNumber))
        {
            throw new FiscalApiException($"{ProviderName} не повернула номер чека у відповіді.");
        }

        _logger.LogInformation(
            "{Provider}: чек для замовлення {OrderId} зареєстровано - {ReceiptNumber}.",
            ProviderName, request.OrderId, receiptNumber);

        return new FiscalReceiptResult(receiptNumber, fiscalSign);
    }

    private async Task<JsonElement> PostAsync(
        object payload,
        FiscalApiTarget target,
        CancellationToken cancellationToken)
    {
        using var content = new StringContent(
            JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        HttpResponseMessage response;
        try
        {
            response = await _httpClient.PostAsync(ResolveEndpoint(target.EndpointUrl), content, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "{Provider}: запит не пройшов.", ProviderName);
            throw new FiscalApiException($"Сервіс {ProviderName} недоступний. Спробуйте пізніше.", ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "{Provider}: таймаут запиту.", ProviderName);
            throw new FiscalApiException($"Час очікування відповіді {ProviderName} вичерпано.", ex);
        }

        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("{Provider}: відповідь кодом {StatusCode}.",
                ProviderName, (int)response.StatusCode);
            throw new FiscalApiException($"{ProviderName} відповіла кодом {(int)response.StatusCode}.");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body);
        }
        catch (JsonException ex)
        {
            throw new FiscalApiException($"{ProviderName} повернула відповідь у неочікуваному форматі.", ex);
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

                _logger.LogWarning("{Provider}: відхилено чек: {Errors}.",
                    ProviderName, string.Join("; ", errors));

                throw new FiscalApiException(errors.Count > 0
                    ? $"{ProviderName} відхилив чек: {string.Join("; ", errors)}"
                    : $"{ProviderName} відхилив чек без пояснення.");
            }

            if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
            {
                throw new FiscalApiException($"{ProviderName} не повернула даних чека у відповіді.");
            }

            // Clone: the parsed document is disposed when this method returns.
            return data.Clone();
        }
    }

    private Uri ResolveEndpoint(string? endpointUrl)
    {
        if (!string.IsNullOrWhiteSpace(endpointUrl))
        {
            var url = endpointUrl.EndsWith('/') ? endpointUrl : endpointUrl + "/";
            return new Uri(url);
        }

        if (_httpClient.BaseAddress is null)
        {
            throw new FiscalApiException(
                "Адреса API Checkbox не налаштована (Fiscal:Checkbox:BaseUrl).");
        }

        return _httpClient.BaseAddress;
    }

    private static string? ReadString(JsonElement element, string property)
        => element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(property, out var value)
            && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
