import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { ApiService } from '../../../core/services/api.service';
import {
  FiscalReceipt,
  FiscalReceiptQuery,
  PagedResult,
} from '../models/fiscal.models';

@Injectable({
  providedIn: 'root',
})
export class FiscalService {
  private readonly api = inject(ApiService);

  getReceipts(query?: FiscalReceiptQuery): Observable<PagedResult<FiscalReceipt>> {
    return this.api.get<PagedResult<FiscalReceipt>>(
      'fiscal/receipts',
      query as Record<string, string | number | boolean | null | undefined>,
    );
  }

  getReceipt(id: number): Observable<FiscalReceipt> {
    return this.api.get<FiscalReceipt>(`fiscal/receipts/${id}`);
  }

  // Retries a Failed receipt through the provider recorded on it. A repeated
  // provider failure answers 200 with the refreshed Failed row - the outcome
  // is data, not an HTTP error. Only Failed receipts are reissuable (400).
  reissueReceipt(id: number): Observable<FiscalReceipt> {
    return this.api.post<FiscalReceipt>(`fiscal/receipts/${id}/reissue`, {});
  }
}
