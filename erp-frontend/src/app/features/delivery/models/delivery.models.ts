// Domain models for the Delivery feature (Stage 28 Крок 5).
// Mirror the backend DTOs in ERP.Modules.Delivery.DTOs
// (ASP.NET Core serializes them to camelCase JSON).
// Enums are numeric because the backend has no JsonStringEnumConverter.

// Mirrors ERP.Modules.Delivery.Enums.ShipmentStatus. Note: this numbering
// starts at Created = 0 and is NOT the same as the Sales DeliveryStatus
// enum, which has an extra None = 0 in front.
export enum ShipmentStatus {
  Created = 0,
  InTransit = 1,
  Delivered = 2,
  Exception = 3,
  Cancelled = 4,
}

// Mirrors ERP.Modules.Delivery.Enums.DeliveryProviderCode.
export enum DeliveryProviderCode {
  NovaPoshta = 0,
  UkrPoshta = 1,
}

// Mirrors ERP.Modules.Delivery.DTOs.PagedResult<T> (the delivery module keeps
// its own copy, same as Purchasing/CRM/Finance).
export interface PagedResult<T> {
  items: T[];
  totalCount: number;
  page: number;
  pageSize: number;
}

// Mirrors ShipmentDto (GET /api/delivery/shipments).
export interface Shipment {
  id: number;
  orderId: number;
  providerId: number;
  providerName: string;
  providerCode: DeliveryProviderCode;
  trackingNumber?: string | null;
  providerShipmentId?: string | null;
  status: ShipmentStatus;
  cost: number;
  currency: string;
  createdAt: string;
  lastSyncedAt?: string | null;
}

// Mirrors ShipmentTrackingDto: one append-only status report from the carrier.
export interface ShipmentTracking {
  id: number;
  status: ShipmentStatus;
  statusDescription?: string | null;
  city?: string | null;
  warehouse?: string | null;
  occurredAt: string;
}

// Mirrors ShipmentDetailsDto (GET /api/delivery/shipments/{id}).
export interface ShipmentDetails extends Shipment {
  updatedAt: string;
  tracking: ShipmentTracking[];
}

// Mirrors DeliveryProviderDto (GET /api/delivery/providers). The carrier API
// key never leaves the server - hasApiKey only tells the UI the provider is
// ready to be called.
export interface DeliveryProvider {
  id: number;
  code: DeliveryProviderCode;
  name: string;
  apiUrl: string;
  isActive: boolean;
  hasApiKey: boolean;
}

// Mirrors CreateShipmentDto (POST /api/delivery/shipments). RecipientName is
// optional and falls back to the order's customer snapshot on the server.
export interface CreateShipmentRequest {
  orderId: number;
  providerId: number;
  senderCity: string;
  recipientCity: string;
  recipientAddress: string;
  recipientName?: string | null;
  recipientPhone: string;
  weightKg: number;
  cost: number;
  comment?: string | null;
}

// Mirrors ShipmentQuery (GET /api/delivery/shipments).
export interface ShipmentQuery {
  orderId?: number;
  providerId?: number;
  status?: ShipmentStatus;
  page?: number;
  pageSize?: number;
}

// Ukrainian labels for the shipment status.
export const SHIPMENT_STATUS_LABELS: Record<ShipmentStatus, string> = {
  [ShipmentStatus.Created]: 'Створено',
  [ShipmentStatus.InTransit]: 'В дорозі',
  [ShipmentStatus.Delivered]: 'Доставлено',
  [ShipmentStatus.Exception]: 'Проблема',
  [ShipmentStatus.Cancelled]: 'Скасовано',
};

// Ukrainian badge classes for the shipment status.
export const SHIPMENT_STATUS_BADGE_CLASSES: Record<ShipmentStatus, string> = {
  [ShipmentStatus.Created]: 'erp-badge--info',
  [ShipmentStatus.InTransit]: 'erp-badge--accent',
  [ShipmentStatus.Delivered]: 'erp-badge--success',
  [ShipmentStatus.Exception]: 'erp-badge--danger',
  [ShipmentStatus.Cancelled]: 'erp-badge--neutral',
};
