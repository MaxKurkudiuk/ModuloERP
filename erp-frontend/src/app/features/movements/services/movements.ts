import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { ApiService } from '../../../core/services/api.service';
import { MovementFilters, PagedMovements } from '../models/movements.models';

@Injectable({
  providedIn: 'root',
})
export class MovementsService {
  private readonly api = inject(ApiService);

  getMovements(
    page: number,
    pageSize: number,
    filters: MovementFilters,
  ): Observable<PagedMovements> {
    return this.api.get<PagedMovements>('stocks/movements', {
      page,
      pageSize,
      warehouseId: filters.warehouseId,
      type: filters.type,
      fromDate: toStartOfDay(filters.fromDate),
      toDate: toEndOfDay(filters.toDate),
    });
  }
}

// <input type="date"> gives a bare yyyy-MM-dd; the backend compares against
// full timestamps, so an empty value means "no bound", otherwise the whole day
// counts (toDate is inclusive through 23:59:59).
function toStartOfDay(date: string): string | undefined {
  return date === '' ? undefined : `${date}T00:00:00`;
}

function toEndOfDay(date: string): string | undefined {
  return date === '' ? undefined : `${date}T23:59:59`;
}
