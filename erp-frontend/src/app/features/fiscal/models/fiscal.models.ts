// Domain models for the Fiscal feature (Stage 28 Крок 5).
// Mirror the backend DTOs in ERP.Modules.Finance.DTOs
// (ASP.NET Core serializes them to camelCase JSON).
// Enums are numeric because the backend has no JsonStringEnumConverter.

// Mirrors ERP.Modules.Finance.Enums.FiscalProvider.
export enum FiscalProvider {
  Checkbox = 0,
  VchasnoCasa = 1,
}

// Mirrors ERP.Modules.Finance.Enums.FiscalReceiptStatus. Sent = the provider
// accepted the receipt; Acknowledged = the provider confirmed registration
// later (reserved for a future status-poll step); Failed = the provider
// rejected or was unreachable - ErrorMessage holds the reason and the
// receipt can be reissued through the API.
export enum FiscalReceiptStatus {
  Sent = 0,
  Failed = 1,
  Acknowledged = 2,
}

// Mirrors the finance module's PagedResult<T> (each module keeps its copy).
export interface PagedResult<T> {
  items: T[];
  totalCount: number;
  page: number;
  pageSize: number;
}

// Mirrors FiscalReceiptDto (GET /api/fiscal/receipts and .../{id}): a fiscal
// receipt is a summary document (total amount only, no line items), so both
// shapes are identical.
export interface FiscalReceipt {
  id: number;
  orderId: number;
  provider: FiscalProvider;
  receiptNumber?: string | null;
  fiscalSign?: string | null;
  amount: number;
  status: FiscalReceiptStatus;
  errorMessage?: string | null;
  sentAt: string;
  updatedAt: string;
}

// Mirrors FiscalReceiptQuery (GET /api/fiscal/receipts).
export interface FiscalReceiptQuery {
  orderId?: number;
  provider?: FiscalProvider;
  status?: FiscalReceiptStatus;
  page?: number;
  pageSize?: number;
}

// Ukrainian labels for the fiscal provider names.
export const FISCAL_PROVIDER_LABELS: Record<FiscalProvider, string> = {
  [FiscalProvider.Checkbox]: 'Checkbox',
  [FiscalProvider.VchasnoCasa]: 'Вчасно.Каса',
};

// Ukrainian labels for the receipt status.
export const FISCAL_STATUS_LABELS: Record<FiscalReceiptStatus, string> = {
  [FiscalReceiptStatus.Sent]: 'Відправлено',
  [FiscalReceiptStatus.Failed]: 'Помилка',
  [FiscalReceiptStatus.Acknowledged]: 'Підтверджено',
};

// Ukrainian badge classes for the receipt status.
export const FISCAL_STATUS_BADGE_CLASSES: Record<FiscalReceiptStatus, string> = {
  [FiscalReceiptStatus.Sent]: 'erp-badge--info',
  [FiscalReceiptStatus.Failed]: 'erp-badge--danger',
  [FiscalReceiptStatus.Acknowledged]: 'erp-badge--success',
};
