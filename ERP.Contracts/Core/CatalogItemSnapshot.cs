namespace ERP.Contracts.Core;

/// <summary>
/// Point-in-time catalog reference data (Stage 31 Крок 4). ADR 0004 §5:
/// snapshots are historical facts — consumers stamp Code/Name (and Sales
/// stamps BasePrice) onto their own rows at write time and never re-join
/// them against live catalog data afterwards.
/// </summary>
/// <param name="Id">Catalog item id (<c>core."Items".Id</c>).</param>
/// <param name="Code">SKU/article code.</param>
/// <param name="Name">Display name.</param>
/// <param name="BasePrice">Catalog base price at read time; Sales prices
/// orders from it at creation, other modules only display it.</param>
public sealed record CatalogItemSnapshot(int Id, string Code, string Name, decimal BasePrice);