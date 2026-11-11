import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { ApiService } from '../../../core/services/api.service';
import {
  CurrencyRateDto,
  CurrencyRateQuery,
  CreateFinancialTransactionDto,
  FinanceSummaryDto,
  FinancialTransactionDto,
  InvoiceDto,
  InvoiceItemDto,
  InvoiceQuery,
  PagedResult,
  RefreshRatesDto,
  TransactionQuery,
} from '../models/finance.models';

@Injectable({
  providedIn: 'root',
})
export class FinanceService {
  private readonly api = inject(ApiService);

  getInvoices(query?: InvoiceQuery): Observable<PagedResult<InvoiceDto>> {
    return this.api.get<PagedResult<InvoiceDto>>('finance/invoices', query as Record<string, string | number | boolean | null | undefined>);
  }

  getInvoice(id: number): Observable<InvoiceDto> {
    return this.api.get<InvoiceDto>(`finance/invoices/${id}`);
  }

  getInvoiceItems(id: number): Observable<InvoiceItemDto[]> {
    return this.api.get<InvoiceItemDto[]>(`finance/invoices/${id}/items`);
  }

  updateInvoiceStatus(id: number, status: string): Observable<InvoiceDto> {
    return this.api.patch<InvoiceDto>(`finance/invoices/${id}/status`, { status });
  }

  syncInvoices(): Observable<number> {
    return this.api.post<number>('finance/invoices/sync', {});
  }

  getTransactions(query?: TransactionQuery): Observable<PagedResult<FinancialTransactionDto>> {
    return this.api.get<PagedResult<FinancialTransactionDto>>('finance/transactions', query as Record<string, string | number | boolean | null | undefined>);
  }

  createTransaction(dto: CreateFinancialTransactionDto): Observable<FinancialTransactionDto> {
    return this.api.post<FinancialTransactionDto>('finance/transactions', dto);
  }

  getTransaction(id: number): Observable<FinancialTransactionDto> {
    return this.api.get<FinancialTransactionDto>(`finance/transactions/${id}`);
  }

  getSummary(from?: string, to?: string): Observable<FinanceSummaryDto> {
    return this.api.get<FinanceSummaryDto>('finance/summary', { from, to } as Record<string, string | number | boolean | null | undefined>);
  }

  getRates(query?: CurrencyRateQuery): Observable<PagedResult<CurrencyRateDto>> {
    return this.api.get<PagedResult<CurrencyRateDto>>('finance/rates', query as Record<string, string | number | boolean | null | undefined>);
  }

  getRate(currencyCode: string, date?: string): Observable<number> {
    return this.api.get<number>(`finance/rates/${currencyCode}`, date ? { date } : undefined);
  }

  refreshRates(dto: RefreshRatesDto): Observable<number> {
    return this.api.post<number>('finance/rates/refresh', dto);
  }
}
