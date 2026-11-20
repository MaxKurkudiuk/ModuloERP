import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { ApiService } from '../../../core/services/api.service';
import {
  CreatePurchaseOrderRequest,
  PagedResult,
  PurchaseOrder,
  PurchaseOrderDetails,
  PurchaseOrderQuery,
  ReorderGenerationResult,
  ReorderRule,
  ReorderRuleQuery,
  ReorderSuggestion,
  SaveReorderRuleRequest,
  SaveSupplierRequest,
  Supplier,
  SupplierDetails,
  SupplierItem,
  SupplierQuery,
  UpsertSupplierItemRequest,
} from '../models/purchasing.models';

// Purchasing API (Stage 20). Endpoints live under /api/purchasing and are
// Admin/Manager only; the backend answers 403 for WarehouseWorker.
@Injectable({
  providedIn: 'root',
})
export class PurchasingService {
  private readonly api = inject(ApiService);

  // --- Suppliers -----------------------------------------------------------

  getSuppliers(query: SupplierQuery = {}): Observable<PagedResult<Supplier>> {
    return this.api.get<PagedResult<Supplier>>('purchasing/suppliers', {
      query: query.query,
      active: query.active,
      page: query.page,
      pageSize: query.pageSize,
    });
  }

  getSupplier(id: number): Observable<SupplierDetails> {
    return this.api.get<SupplierDetails>(`purchasing/suppliers/${id}`);
  }

  createSupplier(request: SaveSupplierRequest): Observable<Supplier> {
    return this.api.post<Supplier>('purchasing/suppliers', request);
  }

  updateSupplier(id: number, request: SaveSupplierRequest): Observable<Supplier> {
    return this.api.put<Supplier>(`purchasing/suppliers/${id}`, request);
  }

  // Soft delete: the supplier is deactivated, its history stays intact.
  deactivateSupplier(id: number): Observable<void> {
    return this.api.delete<void>(`purchasing/suppliers/${id}`);
  }

  getSupplierItems(supplierId: number): Observable<SupplierItem[]> {
    return this.api.get<SupplierItem[]>(`purchasing/suppliers/${supplierId}/items`);
  }

  upsertSupplierItem(
    supplierId: number,
    itemId: number,
    request: UpsertSupplierItemRequest,
  ): Observable<SupplierItem> {
    return this.api.put<SupplierItem>(
      `purchasing/suppliers/${supplierId}/items/${itemId}`,
      request,
    );
  }

  deleteSupplierItem(supplierId: number, itemId: number): Observable<void> {
    return this.api.delete<void>(`purchasing/suppliers/${supplierId}/items/${itemId}`);
  }

  // --- Purchase orders -----------------------------------------------------

  getOrders(query: PurchaseOrderQuery = {}): Observable<PagedResult<PurchaseOrder>> {
    return this.api.get<PagedResult<PurchaseOrder>>('purchasing/orders', {
      status: query.status,
      supplierId: query.supplierId,
      warehouseId: query.warehouseId,
      fromDate: query.fromDate,
      toDate: query.toDate,
      page: query.page,
      pageSize: query.pageSize,
    });
  }

  getOrder(id: number): Observable<PurchaseOrderDetails> {
    return this.api.get<PurchaseOrderDetails>(`purchasing/orders/${id}`);
  }

  createOrder(request: CreatePurchaseOrderRequest): Observable<PurchaseOrderDetails> {
    return this.api.post<PurchaseOrderDetails>('purchasing/orders', request);
  }

  updateOrder(
    id: number,
    request: CreatePurchaseOrderRequest,
  ): Observable<PurchaseOrderDetails> {
    return this.api.put<PurchaseOrderDetails>(`purchasing/orders/${id}`, request);
  }

  // Draft → Ordered. Status-only transitions take no body.
  markOrdered(id: number): Observable<PurchaseOrderDetails> {
    return this.api.post<PurchaseOrderDetails>(`purchasing/orders/${id}/order`, null);
  }

  cancelOrder(id: number): Observable<PurchaseOrderDetails> {
    return this.api.post<PurchaseOrderDetails>(`purchasing/orders/${id}/cancel`, null);
  }

  // Ordered → Received: the backend also posts Inbound stock movements.
  receiveOrder(id: number): Observable<PurchaseOrderDetails> {
    return this.api.post<PurchaseOrderDetails>(`purchasing/orders/${id}/receive`, null);
  }

  // Repair path for a missing Inventory posting (Admin only on the backend).
  repostOrder(id: number): Observable<PurchaseOrderDetails> {
    return this.api.post<PurchaseOrderDetails>(`purchasing/orders/${id}/repost`, null);
  }

  // --- Reorder rules -------------------------------------------------------

  getReorderRules(query: ReorderRuleQuery = {}): Observable<ReorderRule[]> {
    return this.api.get<ReorderRule[]>('purchasing/reorder-rules', {
      active: query.active,
      warehouseId: query.warehouseId,
      supplierId: query.supplierId,
    });
  }

  createReorderRule(request: SaveReorderRuleRequest): Observable<ReorderRule> {
    return this.api.post<ReorderRule>('purchasing/reorder-rules', request);
  }

  updateReorderRule(id: number, request: SaveReorderRuleRequest): Observable<ReorderRule> {
    return this.api.put<ReorderRule>(`purchasing/reorder-rules/${id}`, request);
  }

  // Soft delete; reactivate with updateReorderRule(..., isActive: true).
  deactivateReorderRule(id: number): Observable<void> {
    return this.api.delete<void>(`purchasing/reorder-rules/${id}`);
  }

  getReorderSuggestions(): Observable<ReorderSuggestion[]> {
    return this.api.get<ReorderSuggestion[]>('purchasing/reorder/suggestions');
  }

  // Manual run of the same routine the background worker uses.
  generateReorderDrafts(): Observable<ReorderGenerationResult> {
    return this.api.post<ReorderGenerationResult>('purchasing/reorder/generate', null);
  }
}
