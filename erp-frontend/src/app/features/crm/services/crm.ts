import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { ApiService } from '../../../core/services/api.service';
import {
  AdjustPointsRequest,
  CreateInteractionRequest,
  Customer,
  CustomerDetails,
  CustomerInteraction,
  CustomerQuery,
  CustomerQuote,
  CustomerQuoteRequest,
  DiscountRule,
  LoyaltyAdjustment,
  LoyaltyLedger,
  LoyaltyTierInfo,
  PagedResult,
  RecalculateMetricsResult,
  ReconcileResult,
  SaveCustomerRequest,
  SaveDiscountRuleRequest,
  UpdateCustomerStatusRequest,
} from '../models/crm.models';

// CRM API (Stage 21). Reads of customers/interactions/quote are open to every
// authenticated user (the Sales picker needs them); writes are Admin/Manager;
// discount writes, points adjustments and recalculate/reconcile are Admin only.
@Injectable({
  providedIn: 'root',
})
export class CrmService {
  private readonly api = inject(ApiService);

  // --- Customers -----------------------------------------------------------

  getCustomers(query: CustomerQuery = {}): Observable<PagedResult<Customer>> {
    return this.api.get<PagedResult<Customer>>('crm/customers', {
      query: query.query,
      status: query.status,
      tier: query.tier,
      rfmSegment: query.rfmSegment,
      sortBy: query.sortBy,
      desc: query.desc,
      page: query.page,
      pageSize: query.pageSize,
    });
  }

  getCustomer(id: number): Observable<CustomerDetails> {
    return this.api.get<CustomerDetails>(`crm/customers/${id}`);
  }

  createCustomer(request: SaveCustomerRequest): Observable<CustomerDetails> {
    return this.api.post<CustomerDetails>('crm/customers', request);
  }

  updateCustomer(id: number, request: SaveCustomerRequest): Observable<CustomerDetails> {
    return this.api.put<CustomerDetails>(`crm/customers/${id}`, request);
  }

  updateStatus(
    id: number,
    request: UpdateCustomerStatusRequest,
  ): Observable<CustomerDetails> {
    return this.api.patch<CustomerDetails>(`crm/customers/${id}/status`, request);
  }

  // --- Interactions --------------------------------------------------------

  getInteractions(id: number): Observable<CustomerInteraction[]> {
    return this.api.get<CustomerInteraction[]>(`crm/customers/${id}/interactions`);
  }

  addInteraction(
    id: number,
    request: CreateInteractionRequest,
  ): Observable<CustomerInteraction> {
    return this.api.post<CustomerInteraction>(`crm/customers/${id}/interactions`, request);
  }

  // --- Loyalty -------------------------------------------------------------

  getLoyalty(id: number): Observable<LoyaltyLedger> {
    return this.api.get<LoyaltyLedger>(`crm/customers/${id}/loyalty`);
  }

  adjustPoints(id: number, request: AdjustPointsRequest): Observable<LoyaltyAdjustment> {
    return this.api.post<LoyaltyAdjustment>(`crm/customers/${id}/points/adjust`, request);
  }

  getLoyaltyTiers(): Observable<LoyaltyTierInfo[]> {
    return this.api.get<LoyaltyTierInfo[]>('crm/loyalty/tiers');
  }

  // --- Quote ---------------------------------------------------------------

  getQuote(id: number, request: CustomerQuoteRequest): Observable<CustomerQuote> {
    return this.api.post<CustomerQuote>(`crm/customers/${id}/quote`, request);
  }

  // --- Discount rules ------------------------------------------------------

  getDiscountRules(): Observable<DiscountRule[]> {
    return this.api.get<DiscountRule[]>('crm/discount-rules');
  }

  createDiscountRule(request: SaveDiscountRuleRequest): Observable<DiscountRule> {
    return this.api.post<DiscountRule>('crm/discount-rules', request);
  }

  updateDiscountRule(id: number, request: SaveDiscountRuleRequest): Observable<DiscountRule> {
    return this.api.put<DiscountRule>(`crm/discount-rules/${id}`, request);
  }

  deactivateDiscountRule(id: number): Observable<void> {
    return this.api.delete<void>(`crm/discount-rules/${id}`);
  }

  // --- Maintenance ---------------------------------------------------------

  recalculateMetrics(): Observable<RecalculateMetricsResult> {
    return this.api.post<RecalculateMetricsResult>('crm/customers/recalculate-metrics', {});
  }

  recalculateCustomerMetrics(id: number): Observable<void> {
    return this.api.post<void>(`crm/customers/${id}/recalculate-metrics`, {});
  }

  reconcile(): Observable<ReconcileResult> {
    return this.api.post<ReconcileResult>('crm/customers/reconcile', {});
  }
}
