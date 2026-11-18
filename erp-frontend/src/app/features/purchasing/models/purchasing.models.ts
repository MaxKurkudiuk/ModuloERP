// Domain models for the Purchasing feature (Stage 20).
// Mirror the backend DTOs in ERP.Modules.Purchasing.DTOs
// (ASP.NET Core serializes them to camelCase JSON; enums arrive as numbers).

// Mirrors PurchaseOrderStatus. The backend has no JsonStringEnumConverter,
// so status arrives as a number.
export enum PurchaseOrderStatus {
  Draft = 0,
  Ordered = 1,
  Received = 2,
  Cancelled = 3,
}

// Mirrors PurchaseOrderSource. AutoReorder drafts come from the reorder run.
export enum PurchaseOrderSource {
  Manual = 0,
  AutoReorder = 1,
}

// Mirrors PagedResult<T>.
export interface PagedResult<T> {
  items: T[];
  totalCount: number;
  page: number;
  pageSize: number;
}

// --- Suppliers -------------------------------------------------------------

// Mirrors SupplierDto (GET /api/purchasing/suppliers).
export interface Supplier {
  id: number;
  code: string;
  name: string;
  contactPerson: string;
  email: string;
  phone: string;
  paymentTermsDays: number;
  currency: string;
  leadTimeDays: number;
  minOrderAmount: number;
  isActive: boolean;
  updatedAt: string;
}

// Mirrors SupplierItemDto. ItemCode/ItemName are joined from the catalog.
export interface SupplierItem {
  itemId: number;
  itemCode: string;
  itemName: string;
  unitCost: number;
  currency: string;
  minOrderQuantity: number;
  leadTimeDays: number | null;
  isActive: boolean;
  updatedAt: string;
}

// Mirrors SupplierDetailsDto (GET /api/purchasing/suppliers/{id}).
export interface SupplierDetails extends Supplier {
  address: string;
  deliveryTerms: string;
  notes: string;
  createdAt: string;
  items: SupplierItem[];
}

// Mirrors SaveSupplierDto. The service stores Code upper-case.
export interface SaveSupplierRequest {
  code: string;
  name: string;
  contactPerson: string;
  email: string;
  phone: string;
  address: string;
  paymentTermsDays: number;
  deliveryTerms: string;
  minOrderAmount: number;
  currency: string;
  leadTimeDays: number;
  notes: string;
}

// Mirrors UpsertSupplierItemDto. Currency is inherited from the supplier.
export interface UpsertSupplierItemRequest {
  unitCost: number;
  minOrderQuantity: number;
  leadTimeDays: number | null;
}

// Binds to SupplierQuery. Null/empty values mean "no filter".
export interface SupplierQuery {
  query?: string | null;
  active?: boolean | null;
  page?: number;
  pageSize?: number;
}

// --- Purchase orders -------------------------------------------------------

// Mirrors PurchaseOrderDto (GET /api/purchasing/orders).
export interface PurchaseOrder {
  id: number;
  number: string;
  supplierId: number;
  supplierName: string;
  warehouseId: number;
  status: PurchaseOrderStatus;
  source: PurchaseOrderSource;
  currency: string;
  subtotal: number;
  totalAmount: number;
  expectedDeliveryDate: string | null; // DateOnly → "yyyy-MM-dd"
  itemCount: number;
  createdAt: string;
  orderedAt: string | null;
  receivedAt: string | null;
  cancelledAt: string | null;
}

// Mirrors PurchaseOrderItemDto. Code/name are document snapshots.
export interface PurchaseOrderItem {
  id: number;
  itemId: number;
  itemCode: string;
  itemName: string;
  quantity: number;
  unitCost: number;
  lineTotal: number;
}

// Mirrors PurchaseOrderDetailsDto (GET /api/purchasing/orders/{id}).
export interface PurchaseOrderDetails extends Omit<PurchaseOrder, 'itemCount'> {
  notes: string;
  createdBy: string;
  items: PurchaseOrderItem[];
}

// Mirrors CreatePurchaseOrderItemDto. Omitted unitCost = take the price list.
export interface CreatePurchaseOrderItemRequest {
  itemId: number;
  quantity: number;
  unitCost?: number | null;
}

// Mirrors CreatePurchaseOrderDto (POST/PUT /api/purchasing/orders).
export interface CreatePurchaseOrderRequest {
  supplierId: number;
  warehouseId: number;
  expectedDeliveryDate?: string | null; // "yyyy-MM-dd"
  notes: string;
  items: CreatePurchaseOrderItemRequest[];
}

// Binds to PurchaseOrderQuery.
export interface PurchaseOrderQuery {
  status?: PurchaseOrderStatus | null;
  supplierId?: number | null;
  warehouseId?: number | null;
  fromDate?: string | null; // "yyyy-MM-dd"
  toDate?: string | null; // "yyyy-MM-dd"
  page?: number;
  pageSize?: number;
}

// --- Reorder rules ---------------------------------------------------------

// Mirrors ReorderRuleDto (GET /api/purchasing/reorder-rules).
export interface ReorderRule {
  id: number;
  warehouseId: number;
  warehouseName: string;
  itemId: number;
  itemCode: string;
  itemName: string;
  supplierId: number;
  supplierName: string;
  minQuantity: number;
  targetQuantity: number;
  isActive: boolean;
  createdAt: string;
  updatedAt: string;
}

// Mirrors SaveReorderRuleDto. IsActive lets PUT reactivate a rule.
export interface SaveReorderRuleRequest {
  warehouseId: number;
  itemId: number;
  supplierId: number;
  minQuantity: number;
  targetQuantity: number;
  isActive: boolean;
}

// Binds to ReorderRuleQuery.
export interface ReorderRuleQuery {
  active?: boolean | null;
  warehouseId?: number | null;
  supplierId?: number | null;
}

// Mirrors ReorderSuggestionDto. SkipReason is Ukrainian display text.
export interface ReorderSuggestion {
  ruleId: number;
  warehouseId: number;
  warehouseName: string;
  itemId: number;
  itemCode: string;
  itemName: string;
  supplierId: number;
  supplierName: string;
  currentQuantity: number;
  minQuantity: number;
  targetQuantity: number;
  suggestedQuantity: number;
  unitCost: number | null;
  currency: string | null;
  canGenerate: boolean;
  skipReason: string | null;
}

// Mirrors ReorderGeneratedOrderDto (a Draft order created by a reorder run).
export interface ReorderGeneratedOrder {
  id: number;
  number: string;
  supplierId: number;
  supplierName: string;
  warehouseId: number;
  warehouseName: string;
  itemCount: number;
  totalAmount: number;
  currency: string;
}

// Mirrors ReorderSkippedItemDto (triggered rule that could not become a line).
export interface ReorderSkippedItem {
  ruleId: number;
  warehouseId: number;
  warehouseName: string;
  itemId: number;
  itemCode: string;
  itemName: string;
  reason: string;
}

// Mirrors ReorderGenerationResultDto (POST /api/purchasing/reorder/generate).
export interface ReorderGenerationResult {
  generatedAt: string;
  createdOrders: ReorderGeneratedOrder[];
  skippedItems: ReorderSkippedItem[];
}
