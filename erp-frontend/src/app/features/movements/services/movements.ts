import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { ApiService } from '../../../core/services/api.service';
import { ExportFormat, MovementFilters, PagedMovements } from '../models/movements.models';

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

  // Exports the journal with the current filters; the backend ignores paging,
  // so the file always contains the full filtered set (newest first).
  exportMovements(filters: MovementFilters, format: ExportFormat): Observable<Blob> {
    return this.api.download('stocks/movements/export', {
      warehouseId: filters.warehouseId,
      type: filters.type,
      fromDate: toStartOfDay(filters.fromDate),
      toDate: toEndOfDay(filters.toDate),
      format,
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
