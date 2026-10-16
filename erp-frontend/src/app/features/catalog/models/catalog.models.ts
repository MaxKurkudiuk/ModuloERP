// Domain models for the Catalog feature.
// Mirror the backend DTOs in ERP.Core.DTOs
// (ASP.NET Core serializes them to camelCase JSON).

// Mirrors CatalogItemDto (GET /api/items).
export interface CatalogItem {
  id: number;
  code: string;
  name: string;
  basePrice: number;
}

// Mirrors CreateItemDto (POST /api/items).
export interface CreateItemRequest {
  code: string;
  name: string;
  basePrice: number;
}
