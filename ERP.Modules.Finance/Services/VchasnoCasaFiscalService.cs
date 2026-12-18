using System.Globalization;
using System.Text;
using System.Text.Json;
using ERP.Core.Exceptions;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Finance.Services;

/// <summary>
/// Вчасно.Каса ПРРО client (Stage 28 step 3): posts the receipt to
/// <c>api/v1/receipts</c> under the configured base address; the answer is
/// <c>{ success, data, errors[] }</c>.
/// </summary>
/// <remarks>
/// CONTRACT NOT CONFIRMED: the provider's API could not be checked (no API key,
/// docs unavailable offline), so the payload shapes below are a placeholder kept
/// isolated in this file - replace them once the contract is agreed with
/// Вчасно.Каса. Everything above the wire (<c>FiscalService</c>, storage) is
/// contract-agnostic and stays unchanged.
/// </remarks>
public class VchasnoCasaFiscalService(HttpClient httpClient, ILogger<VchasnoCasaFiscalService> logger)
    : IFiscalProviderService
{
    private const string ProviderName = "Вчасно.Каса";
    private const string ReceiptsPath = "api/v1/receipts";

    private readonly HttpClient _httpClient = httpClient;
    private readonly ILogger<VchasnoCasaFiscalService> _logger = logger;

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

    /// <summary>
    /// Combines the typed client's BaseAddress with a per-call endpoint
    /// override: an absolute override wins as the base, otherwise the
    /// configured base is used; the receipts path is always appended.
    /// </summary>
    private Uri ResolveEndpoint(string? endpointUrl)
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
            throw new FiscalApiException(
                "Адреса API Вчасно.Каса не налаштована (Fiscal:VchasnoCasa:BaseUrl).");
        }

        return new Uri(baseAddress, ReceiptsPath);
    }

    private static string? ReadString(JsonElement element, string property)
        => element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(property, out var value)
            && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
