import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { provideCharts, withDefaultRegisterables } from 'ng2-charts';
import { UiTable } from '../../shared/components/ui-table/ui-table';
import { AnalyticsSummary, LowStockItem } from './models/dashboard.models';
import { AnalyticsService } from './services/analytics';

@Component({
  selector: 'app-dashboard',
  imports: [UiTable],
  templateUrl: './dashboard.html',
  styleUrl: './dashboard.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
  // Stage 24: register Chart.js with the lazy dashboard chunk so the charts
  // do not inflate the initial bundle.
  providers: [provideCharts(withDefaultRegisterables())],
})
export class Dashboard implements OnInit {
  private readonly analytics = inject(AnalyticsService);

  readonly summary = signal<AnalyticsSummary | null>(null);
  readonly isLoadingSummary = signal(true);
  readonly summaryError = signal<string | null>(null);

  readonly lowStock = signal<LowStockItem[]>([]);
  readonly isLoadingLowStock = signal(true);
  readonly lowStockError = signal<string | null>(null);

  readonly lowStockColumns = [
    { key: 'itemCode', label: 'Артикул' },
    { key: 'itemName', label: 'Назва товару' },
    { key: 'warehouseName', label: 'Склад' },
    { key: 'quantity', label: 'Залишок', align: 'right' as const },
  ];

  readonly lowStockRows = computed<Record<string, unknown>[]>(() =>
    this.lowStock().map((item) => ({
      itemCode: item.itemCode,
      itemName: item.itemName,
      warehouseName: item.warehouseName,
      quantity: item.quantity,
    })),
  );

  // Alert: fully depleted positions get a light red row.
  lowStockRowClass(row: Record<string, unknown>): string {
    return row['quantity'] === 0 ? 'bg-red-50' : '';
  }

  ngOnInit(): void {
    this.loadSummary();
    this.loadLowStock();
  }

  loadSummary(): void {
    this.isLoadingSummary.set(true);
    this.summaryError.set(null);
    this.analytics.getSummary().subscribe({
      next: (summary) => {
        this.summary.set(summary);
        this.isLoadingSummary.set(false);
      },
      error: () => {
        this.summary.set(null);
        this.summaryError.set('Не вдалося завантажити метрики.');
        this.isLoadingSummary.set(false);
      },
    });
  }

  loadLowStock(): void {
    this.isLoadingLowStock.set(true);
    this.lowStockError.set(null);
    this.analytics.getLowStock().subscribe({
      next: (rows) => {
        this.lowStock.set(rows);
        this.isLoadingLowStock.set(false);
      },
      error: () => {
        this.lowStockError.set('Не вдалося завантажити критичні залишки.');
        this.isLoadingLowStock.set(false);
      },
    });
  }
}
