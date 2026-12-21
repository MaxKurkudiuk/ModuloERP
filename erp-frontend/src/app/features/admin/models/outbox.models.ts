// Outbox admin models (Stage 25 Step 6). Mirror ERP.Core/DTOs/OutboxAdminDtos.cs
// except for OutboxStatus.contexts (Stage 30 Крок 4 bus-outbox counters per
// context) — additive on the wire, the UI does not consume it yet.
// Status arrives as a string ("Processed" | "Failed" | "Pending") because the
// backend derives it; dates are ISO strings.

export type OutboxMessageStatus = 'Processed' | 'Failed' | 'Pending';

export interface OutboxMessage {
  id: string;
  type: string;
  status: OutboxMessageStatus;
  occurredAt: string;
  processedAt: string | null;
  retries: number;
  maxRetries: number;
  error: string | null;
  payload: string;
}

export interface OutboxPage {
  items: OutboxMessage[];
  totalCount: number;
  page: number;
  pageSize: number;
}

export interface OutboxStatus {
  pending: number;
  failed: number;
  processed: number;
  lastProcessedAt: string | null;
  checkedAt: string;
}

export interface OutboxQuery {
  processed?: boolean | null;
  page?: number;
  pageSize?: number;
}

export interface OutboxProcessNowResult {
  attempted: number;
}

export interface OutboxCleanupResult {
  deleted: number;
  cutoff: string;
}
