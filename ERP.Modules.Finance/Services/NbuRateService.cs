using System.Text.Json;
using ERP.Modules.Finance.Entities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ERP.Modules.Finance.Services;

/// <summary>
/// NBU exchange rate client: https://bank.gov.ua/NBUStatService/v1/statdirectory/exchange?json
/// </summary>
public interface INbuRateService
{
    /// <summary>
    /// Gets the UAH-per-1-unit rate for <paramref name="currencyCode"/> on <paramref name="date"/>.
    /// Returns null if NBU has no rate for that currency/date.
    /// </summary>
    Task<decimal?> GetRateAsync(string currencyCode, DateTime date, CancellationToken cancellationToken = default);
}

public class NbuRateOptions
{
    public const string Nbu = "Nbu";
    public string BaseUrl { get; set; } = "https://bank.gov.ua";
}

public class NbuRateService(HttpClient httpClient, IOptions<NbuRateOptions> options, ILogger<NbuRateService> logger)
    : INbuRateService
{
    private readonly HttpClient _httpClient = httpClient;
    private readonly NbuRateOptions _options = options.Value;
    private readonly ILogger<NbuRateService> _logger = logger;

    public async Task<decimal?> GetRateAsync(string currencyCode, DateTime date, CancellationToken cancellationToken = default)
    {
        var dateParam = date.ToString("yyyyMMdd");
        var url = $"{_options.BaseUrl.TrimEnd('/')}/NBUStatService/v1/statdirectory/exchange?json&date={dateParam}";

        try
        {
            var response = await _httpClient.GetAsync(url, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("NBU API returned {StatusCode} for {Currency} on {Date}.",
                    (int)response.StatusCode, currencyCode, date.ToString("yyyy-MM-dd"));
                return null;
            }

            var json = await response.Content.ReadAsStringAsync(cancellationToken);
            using var doc = JsonDocument.Parse(json);

            foreach (var element in doc.RootElement.EnumerateArray())
            {
                var cc = element.GetProperty("cc").GetString()?.Trim().ToUpperInvariant();
                if (cc != currencyCode)
                    continue;

                var rate = element.GetProperty("rate").GetDecimal();
                return rate;
            }

            _logger.LogInformation("NBU has no rate for {Currency} on {Date}.", currencyCode, date.ToString("yyyy-MM-dd"));
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "NBU request failed for {Currency} on {Date}.", currencyCode, date.ToString("yyyy-MM-dd"));
            return null;
        }
    }
}
