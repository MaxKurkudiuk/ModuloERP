// Domain models for the CRM feature (Stage 21).
// Mirror the backend DTOs in ERP.Modules.CRM.DTOs (ASP.NET Core serializes
// them to camelCase JSON). The API has no global JsonStringEnumConverter, so
// every enum arrives as a number — except RfmSegment, which is intentionally
// sent as a stable English key and labelled in Ukrainian by crm-labels.ts.

// Mirrors CustomerStatus. 0=Active, 1=Inactive, 2=Blocked.
export enum CustomerStatus {
  Active = 0,
  Inactive = 1,
  Blocked = 2,
}

// Mirrors LoyaltyTier. Thresholds live on the backend and are read through
// GET /api/crm/loyalty/tiers.
export enum LoyaltyTier {
  Bronze = 0,
  Silver = 1,
  Gold = 2,
  Platinum = 3,
}

// Mirrors InteractionType. Interactions are append-only.
export enum InteractionType {
  Call = 0,
  Email = 1,
  Meeting = 2,
  Note = 3,
  Complaint = 4,
}

// Mirrors DiscountType. Percent treats Value as a percentage, Fixed as UAH.
export enum DiscountType {
  Percent = 0,
  Fixed = 1,
}

// Mirrors LoyaltyTransactionType. Points are stored positive; the type decides
// whether they credit or debit the balance.
export enum LoyaltyTransactionType {
  Earn = 0,
  Redeem = 1,
  ReverseEarn = 2,
  RestoreRedeem = 3,
  Adjust = 4,
  Backfill = 5,
}

// Mirrors RfmSegment — the one enum serialized as a string key
// (RfmSegment is recomputed by CustomerMetricsService on the backend).
export type RfmSegment =
  | 'New'
  | 'Champions'
  | 'Loyal'
  | 'Potential'
  | 'AtRisk'
  | 'Lost'
  | 'Regular';

// Backend order of RfmSegment, for filter dropdowns.
export const RFM_SEGMENTS: readonly RfmSegment[] = [
  'New',
  'Champions',
  'Loyal',
  'Potential',
  'AtRisk',
  'Lost',
  'Regular',
];

// Mirrors PagedResult<T> (Inventory/Purchasing/Crm share the envelope).
export interface PagedResult<T> {
  items: T[];
  totalCount: number;
  page: number;
  pageSize: number;
}

// Mirrors CustomerListDto (GET /api/crm/customers). Carries the metrics the
// list columns need, so the list does not fetch each card separately.
export interface Customer {
  id: number;
  code: string;
  name: string;
  phone: string | null;
  email: string | null;
  status: CustomerStatus;
  tier: LoyaltyTier;
  rfmSegment: RfmSegment;
  ordersCount: number;
  totalSpent: number;
  lastOrderAt: string | null;
  createdAt: string;
}

// Mirrors CustomerDetailsDto (GET /api/crm/customers/{id}).
export interface CustomerDetails {
  id: number;
  code: string;
  name: string;
  phone: string | null;
  email: string | null;
  address: string | null;
  notes: string | null;
  status: CustomerStatus;
  ordersCount: number;
  totalSpent: number;
  pipelineAmount: number;
  firstOrderAt: string | null;
  lastOrderAt: string | null;
  rfmScore: string;
  rfmSegment: RfmSegment;
  createdAt: string;
  updatedAt: string;
  loyalty: LoyaltyAccount | null;
}

// Mirrors LoyaltyAccountDto nested in CustomerDetailsDto.
export interface LoyaltyAccount {
  pointsBalance: number;
  tier: LoyaltyTier;
  totalEarned: number;
  totalRedeemed: number;
  updatedAt: string;
}

// Mirrors CustomerQuery. Null/undefined filters mean "no filter".
// SortBy accepts name (default), ltv, lastOrder, created.
export interface CustomerQuery {
  query?: string | null;
  status?: CustomerStatus | null;
  tier?: LoyaltyTier | null;
  rfmSegment?: RfmSegment | null;
  sortBy?: string | null;
  desc?: boolean | null;
  page?: number | null;
  pageSize?: number | null;
}

// Mirrors InteractionDto (GET /api/crm/customers/{id}/interactions).
export interface CustomerInteraction {
  id: number;
  customerId: number;
  type: InteractionType;
  subject: string;
  notes: string | null;
  occurredAt: string;
  createdBy: string;
  createdAt: string;
}

// Mirrors LoyaltyLedgerDto (GET /api/crm/customers/{id}/loyalty).
export interface LoyaltyLedger {
  customerId: number;
  pointsBalance: number;
  tier: LoyaltyTier;
  totalEarned: number;
  totalRedeemed: number;
  transactions: LoyaltyTransaction[];
}

// Mirrors LoyaltyTransactionDto.
export interface LoyaltyTransaction {
  id: number;
  orderId: number | null;
  type: LoyaltyTransactionType;
  points: number;
  reason: string | null;
  createdAt: string;
}

// Mirrors DiscountRuleDto (GET /api/crm/discount-rules).
export interface DiscountRule {
  id: number;
  name: string;
  type: DiscountType;
  value: number;
  appliesToTier: LoyaltyTier | null;
  appliesToSegment: RfmSegment | null;
  minOrderAmount: number | null;
  validFrom: string | null;
  validTo: string | null;
  priority: number;
  isActive: boolean;
  createdAt: string;
  updatedAt: string;
}

// Mirrors CustomerQuoteDto (POST /api/crm/customers/{id}/quote). Read-only:
// nothing is reserved until the order commits.
export interface CustomerQuote {
  customerId: number;
  customerName: string;
  customerPhone: string;
  loyaltyTier: string;
  loyaltyTierName: string;
  subtotal: number;
  discountRuleId: number | null;
  discountRuleName: string | null;
  discountPercent: number;
  discountAmount: number;
  pointsRedeemed: number;
  pointsDiscountAmount: number;
  maxRedeemablePoints: number;
  totalAmount: number;
}

// Mirrors LoyaltyTierDto (GET /api/crm/loyalty/tiers).
export interface LoyaltyTierInfo {
  tier: LoyaltyTier;
  name: string;
  minLifetimeValue: number;
  discountPercent: number;
}

// Mirrors LoyaltyAdjustmentDto (POST .../points/adjust).
export interface LoyaltyAdjustment {
  customerId: number;
  appliedPoints: number;
  pointsBalance: number;
  totalEarned: number;
  totalRedeemed: number;
}

// Mirrors RecalculateMetricsResultDto (POST /api/crm/customers/recalculate-metrics).
export interface RecalculateMetricsResult {
  customersUpdated: number;
}

// Mirrors ReconcileResultDto (POST /api/crm/customers/reconcile).
export interface ReconcileResult {
  scanned: number;
  created: number;
  updated: number;
  discrepancies: number;
  messages: string[];
}

// --- Request payloads ------------------------------------------------------

// Mirrors SaveCustomerDto (shared by POST and PUT). Code and Status are
// server-owned; Phone is normalized to +380XXXXXXXXX by the backend.
export interface SaveCustomerRequest {
  name: string;
  phone: string;
  email: string | null;
  address: string | null;
  notes: string | null;
}

// Mirrors UpdateCustomerStatusDto.
export interface UpdateCustomerStatusRequest {
  status: CustomerStatus;
}

// Mirrors CreateInteractionDto. OccurredAt is optional (defaults to "now").
export interface CreateInteractionRequest {
  type: InteractionType;
  subject: string;
  notes: string | null;
  occurredAt: string | null;
}

// Mirrors AdjustPointsDto. Points is signed: positive credits, negative debits.
export interface AdjustPointsRequest {
  points: number;
  reason: string;
}

// Mirrors CustomerQuoteRequestDto.
export interface CustomerQuoteRequest {
  subtotal: number;
  redeemPoints: number;
}

// Mirrors SaveDiscountRuleDto (shared by POST and PUT).
export interface SaveDiscountRuleRequest {
  name: string;
  type: DiscountType;
  value: number;
  appliesToTier: LoyaltyTier | null;
  appliesToSegment: RfmSegment | null;
  minOrderAmount: number | null;
  validFrom: string | null;
  validTo: string | null;
  priority: number;
  isActive: boolean;
}
