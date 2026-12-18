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

// Mirrors the Sales-side DeliveryStatus enum (Stage 28): the lifecycle mirror
// of the delivery module's shipment status. None = no ТТН created yet.
// Note: this numbering differs from the delivery module's ShipmentStatus,
// which starts at Created = 0.
export enum DeliveryStatus {
  None = 0,
  Created = 1,
  InTransit = 2,
  Delivered = 3,
  Exception = 4,
  Cancelled = 5,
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

  // Stage 28: filled by ERP.Modules.Delivery when a ТТН is created/synced.
  // Optional in the TS model so pre-Stage-28 fixtures may omit them; the
  // backend always sends the full set.
  trackingNumber?: string | null;
  shippingProviderId?: number | null;
  shippedAt?: string | null;
  deliveryCost?: number;
  deliveryStatus?: DeliveryStatus;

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
  // Stage 28 Крок 5: optional delivery prefill. The ТТН created later through
  // ERP.Modules.Delivery may overwrite both values; omit them when unset.
  shippingProviderId?: number | null;
  deliveryCost?: number | null;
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
