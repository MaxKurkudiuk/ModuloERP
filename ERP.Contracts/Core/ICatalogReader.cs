namespace ERP.Contracts.Core;

/// <summary>
/// Read contract over the product catalog (<c>core."Items"</c>) — Stage 31
/// Крок 4. Inventory, Sales and Purchasing used to query <c>CoreDbContext</c>
/// directly for item codes/names/prices; this interface is their only catalog
/// access now, so no module injects a foreign <c>DbContext</c> for reference
/// data (Context-Map forbidden link #1).
/// <para>
/// The implementation is in-process (<c>ERP.Core.Services.CoreCatalogReader</c>)
/// while the modular monolith shares one database; Stage 32/34 swap the
/// registration for an HTTP client with retry/circuit-breaker policies when
/// Core becomes a separate service. The contract itself stays dependency-free
/// (ADR 0004 §6): primitives and own DTOs only.
/// </para>
/// </summary>
public interface ICatalogReader
{
    /// <summary>
    /// Returns the catalog item or <c>null</c> when the id does not exist —
    /// callers decide whether a missing item is an error (Sales, Purchasing
    /// validation) or display degradation (Inventory "—").
    /// </summary>
    Task<CatalogItemSnapshot?> GetItemAsync(
        int itemId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Batch variant: returns a snapshot per known id (unknown ids are simply
    /// absent from the result — the caller compares against its own id list).
    /// </summary>
    Task<IReadOnlyList<CatalogItemSnapshot>> GetItemsAsync(
        IEnumerable<int> itemIds, CancellationToken cancellationToken = default);
}