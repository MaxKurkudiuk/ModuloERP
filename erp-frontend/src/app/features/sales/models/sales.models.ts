// Domain models for the Sales feature.
// Mirror the backend DTOs in ERP.Modules.Sales.DTOs
// (ASP.NET Core serializes them to camelCase JSON).

// Mirrors the OrderStatus enum. The backend has no JsonStringEnumConverter,
// so status arrives as a number: 0=Pending, 1=Paid, 2=Shipped, 3=Cancelled.
export enum OrderStatus {
  Pending = 0,
  Paid = 1,
  Shipped = 2,
  Cancelled = 3,
}

// Mirrors the PaymentStatus enum. 0=Unpaid, 1=Paid, 2=Cancelled.
export enum PaymentStatus {
  Unpaid = 0,
  Paid = 1,
  Cancelled = 2,
}

// Mirrors OrderItemDetailsDto.
export interface OrderItemRow {
  id: number;
  itemId: number;
  itemCode: string;
  itemName: string;
  quantity: number;
  priceAtSale: number;
}

// Mirrors OrderDetailsDto. customerInfo arrives as a raw JSON string
// (it is stored in a jsonb column) — parse it where needed.
export interface OrderDetails {
  id: number;
  userId: number;
  status: OrderStatus;
  paymentStatus: PaymentStatus;
  totalAmount: number;
  createdAt: string;
  customerInfo: string;
  items: OrderItemRow[];
  refundRequired: boolean;
}

// Subset of OrderDetailsDto used by the CRM customer card (Stage 21.7): the
// totals and loyalty breakdown, without the line items that stay in Sales.
// Stage 21.9 folds this into OrderDetails once the Sales models drop
// `customerInfo`.
export interface CustomerOrderRow {
  id: number;
  customerId: number | null;
  customerName: string;
  customerPhone: string;
  status: OrderStatus;
  paymentStatus: PaymentStatus;
  subtotal: number;
  discountPercent: number;
  discountAmount: number;
  pointsRedeemed: number;
  pointsDiscountAmount: number;
  totalAmount: number;
  createdAt: string;
}

// Mirrors CreateOrderDto.
export interface CreateOrderRequest {
  customerInfo: Record<string, string>;
  items: CreateOrderItemRequest[];
  warehouseId: number;
}

// Mirrors CreateOrderItemDto.
export interface CreateOrderItemRequest {
  itemId: number;
  quantity: number;
}

// Mirrors CatalogItemDto (GET /api/items).
export interface CatalogItem {
  id: number;
  code: string;
  name: string;
  basePrice: number;
}
