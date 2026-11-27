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

// Mirrors OrderDetailsDto. The customer name/phone are snapshots taken at
// checkout; customerId is null only for legacy orders created before the CRM
// migration. Amounts are the CRM quote stored verbatim by Sales.
export interface OrderDetails {
  id: number;
  userId: number;
  customerId: number | null;
  customerName: string;
  customerPhone: string;
  subtotal: number;
  discountPercent: number;
  discountAmount: number;
  pointsRedeemed: number;
  pointsDiscountAmount: number;
  status: OrderStatus;
  paymentStatus: PaymentStatus;
  totalAmount: number;
  createdAt: string;
  refundRequired: boolean;
  items: OrderItemRow[];
}

// Mirrors CreateOrderDto. Only the customer id and the points the customer
// wants to spend are sent: Sales asks CRM for the authoritative quote, so the
// client cannot dictate prices or discounts.
export interface CreateOrderRequest {
  customerId: number;
  redeemPoints: number;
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
