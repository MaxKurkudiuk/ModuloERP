// Domain models for the Finance feature.
// Mirror the backend DTOs in ERP.Modules.Finance.DTOs
// (ASP.NET Core serializes them to camelCase JSON).
// Enums are numeric because the backend has no JsonStringEnumConverter.

// Mirrors ERP.Modules.Finance.Enums.InvoiceStatus.
export enum InvoiceStatus {
  Issued = 0,
  Paid = 1,
  Void = 2,
  Refunded = 3,
}

// Mirrors ERP.Modules.Finance.Enums.TransactionType.
export enum TransactionType {
  Income = 0,
  Expense = 1,
}

// Mirrors ERP.Modules.Finance.Enums.TransactionCategory.
export enum TransactionCategory {
  Sales = 0,
  Rent = 1,
  Salary = 2,
  Purchase = 3,
  Refund = 4,
  Other = 5,
}

// Mirrors InvoiceDto (GET /api/finance/invoices).
export interface InvoiceDto {
  id: number;
  number: string;
  orderId: number;
  customerName: string;
  customerInfo: string;
  currency: string;
  exchangeRate: number;
  subtotal: number;
  totalAmount: number;
  status: InvoiceStatus;
  issuedAt: string;
  dueAt: string;
  paidAt?: string;
  createdAt: string;
  // Stage 31 Крок 2 (ADR 0003): true on the PATCH /status response when the
  // invoice moved to Paid/Void — the order sync is asynchronous (integration
  // events), so the UI can show «Синхронізація…». Always false on reads.
  paymentSyncPending?: boolean;
  items?: InvoiceItemDto[];
}

// Mirrors InvoiceItemDto (GET /api/finance/invoices/{id}/items).
export interface InvoiceItemDto {
  id: number;
  invoiceId: number;
  itemId: number;
  itemCode: string;
  itemName: string;
  quantity: number;
  unitPrice: number;
  lineTotal: number;
}

// Mirrors FinancialTransactionDto (GET /api/finance/transactions).
export interface FinancialTransactionDto {
  id: number;
  type: TransactionType;
  category: TransactionCategory;
  amount: number;
  currency: string;
  exchangeRate: number;
  amountBase: number;
  occurredAt: string;
  description: string;
  invoiceId?: number;
  sourceKey?: string;
  createdBy: string;
  createdAt: string;
}

// Mirrors CreateFinancialTransactionDto (POST /api/finance/transactions).
export interface CreateFinancialTransactionDto {
  type: TransactionType;
  category: TransactionCategory;
  amount: number;
  currency?: string;
  exchangeRate?: number;
  occurredAt?: string;
  description?: string;
  invoiceId?: number;
  sourceKey?: string;
}

// Mirrors InvoiceQuery / TransactionQuery / CurrencyRateQuery.
export interface InvoiceQuery {
  page?: number;
  pageSize?: number;
  status?: string;
  fromDate?: string;
  toDate?: string;
}

export interface TransactionQuery {
  page?: number;
  pageSize?: number;
  type?: string;
  category?: string;
  fromDate?: string;
  toDate?: string;
}

export interface CurrencyRateQuery {
  currencyCode?: string;
  fromDate?: string;
  toDate?: string;
  page?: number;
  pageSize?: number;
}

// Mirrors FinanceSummaryDto (GET /api/finance/summary).
export interface FinanceSummaryDto {
  income: number;
  expenses: number;
  netProfit: number;
  invoicesIssued: number;
  invoicesPaid: number;
  unpaidAmount: number;
  periodFrom: string;
  periodTo: string;
}

// Mirrors CurrencyRateDto (GET /api/finance/rates).
export interface CurrencyRateDto {
  id: number;
  currencyCode: string;
  rate: number;
  effectiveDate: string;
  source: string;
  fetchedAt: string;
}

// Mirrors RefreshRatesDto (POST /api/finance/rates/refresh).
export interface RefreshRatesDto {
  currencyCode?: string;
  date?: string;
}

// Paged result wrapper mirroring ERP.Modules.Finance.DTOs.PagedResult<T>.
export interface PagedResult<T> {
  items: T[];
  totalCount: number;
  page: number;
  pageSize: number;
}

// Ukrainian labels for invoice status badges.
export const INVOICE_STATUS_LABELS: Record<InvoiceStatus, string> = {
  [InvoiceStatus.Issued]: 'Виставлено',
  [InvoiceStatus.Paid]: 'Оплачено',
  [InvoiceStatus.Void]: 'Скасовано',
  [InvoiceStatus.Refunded]: 'Повернено',
};

// Ukrainian badge classes for invoice status.
export const INVOICE_STATUS_BADGE_CLASSES: Record<InvoiceStatus, string> = {
  [InvoiceStatus.Issued]: 'erp-badge--warning',
  [InvoiceStatus.Paid]: 'erp-badge--success',
  [InvoiceStatus.Void]: 'erp-badge--danger',
  [InvoiceStatus.Refunded]: 'erp-badge--purple',
};

// Ukrainian labels for transaction type.
export const TRANSACTION_TYPE_LABELS: Record<TransactionType, string> = {
  [TransactionType.Income]: 'Дохід',
  [TransactionType.Expense]: 'Витрата',
};

// Ukrainian badge classes for transaction type.
export const TRANSACTION_TYPE_BADGE_CLASSES: Record<TransactionType, string> = {
  [TransactionType.Income]: 'erp-badge--success',
  [TransactionType.Expense]: 'erp-badge--danger',
};

// Ukrainian labels for transaction category.
export const TRANSACTION_CATEGORY_LABELS: Record<TransactionCategory, string> = {
  [TransactionCategory.Sales]: 'Продажі',
  [TransactionCategory.Rent]: 'Оренда',
  [TransactionCategory.Salary]: 'Зарплата',
  [TransactionCategory.Purchase]: 'Закупівля',
  [TransactionCategory.Refund]: 'Повернення',
  [TransactionCategory.Other]: 'Інше',
};
