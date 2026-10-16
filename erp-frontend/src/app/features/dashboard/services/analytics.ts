import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { ApiService } from '../../../core/services/api.service';
import { AnalyticsSummary } from '../models/dashboard.models';

@Injectable({
  providedIn: 'root',
})
export class AnalyticsService {
  private readonly api = inject(ApiService);

  getSummary(): Observable<AnalyticsSummary> {
    return this.api.get<AnalyticsSummary>('analytics/summary');
  }
}
