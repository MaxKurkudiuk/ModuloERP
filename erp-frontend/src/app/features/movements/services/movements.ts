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
// UTC timestamps, so an empty value means "no bound", otherwise the whole
// *local* day counts (sent as UTC ISO — with a Z suffix, which also keeps
// Npgsql happy against its timestamptz column).
function toStartOfDay(date: string): string | undefined {
  return date === '' ? undefined : new Date(`${date}T00:00:00`).toISOString();
}

function toEndOfDay(date: string): string | undefined {
  return date === '' ? undefined : new Date(`${date}T23:59:59`).toISOString();
}
