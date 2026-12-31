using System.Net.Http.Json;
using ERP.Contracts.Core;

namespace ERP.Services.Inventory.Catalog;

/// <inheritdoc cref="InventoryCatalogExtension"/>
public sealed class HttpCatalogReader(
    HttpClient httpClient,
    IHttpContextAccessor httpContextAccessor,
    ILogger<HttpCatalogReader> logger) : ICatalogReader
{
    private readonly HttpClient _httpClient = httpClient;
    private readonly IHttpContextAccessor _httpContextAccessor = httpContextAccessor;
    private readonly ILogger<HttpCatalogReader> _logger = logger;

    public async Task<CatalogItemSnapshot?> GetItemAsync(
        int itemId, CancellationToken cancellationToken = default)
    {
        var items = await GetItemsAsync([itemId], cancellationToken);
        return items.Count > 0 ? items[0] : null;
    }

    public async Task<IReadOnlyList<CatalogItemSnapshot>> GetItemsAsync(
        IEnumerable<int> itemIds, CancellationToken cancellationToken = default)
    {
        var ids = itemIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "api/v1/items");
            var authorization = _httpContextAccessor.HttpContext?.Request.Headers.Authorization.ToString();
            if (!string.IsNullOrWhiteSpace(authorization))
            {
                request.Headers.TryAddWithoutValidation("Authorization", authorization);
            }

            var response = await _httpClient.SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();

            var items = await response.Content.ReadFromJsonAsync<List<CatalogItemResponse>>(cancellationToken: cancellationToken);
            if (items is null)
            {
                return [];
            }

            return items
                .Where(item => ids.Contains(item.Id))
                .Select(item => new CatalogItemSnapshot(item.Id, item.Code, item.Name, item.BasePrice))
                .ToList();
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // Timeout/retry/circuit-breaker exhaustion or a non-success status:
            // degrade to "no catalog data" and let callers use their "—"
            // fallback, exactly as an unknown item does in-process.
            _logger.LogWarning(ex, "Catalog read failed; degrading item names/codes to empty.");
            return [];
        }
    }

    // Mirrors ERP.Core.DTOs.CatalogItemDto (camelCase wire format); kept local
    // so the service does not depend on a Core host DTO.
    private sealed record CatalogItemResponse(int Id, string Code, string Name, decimal BasePrice);
}