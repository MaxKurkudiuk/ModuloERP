import {
  ChangeDetectionStrategy,
  Component,
  OnInit,
  computed,
  inject,
  signal,
} from '@angular/core';
import { provideCharts, withDefaultRegisterables } from 'ng2-charts';
import { UiTable } from '../../shared/components/ui-table/ui-table';
import { OrdersByWarehouseChart } from './components/orders-by-warehouse-chart/orders-by-warehouse-chart';
import {
  SalesDynamicsChart,
  SalesGrouping,
} from './components/sales-dynamics-chart/sales-dynamics-chart';
import {
  AnalyticsSummary,
  LowStockItem,
  OrdersByWarehouse,
  SalesDynamicsPoint,
} from './models/dashboard.models';
import { AnalyticsService } from './services/analytics';

// Window presets for both charts. `month` is the current month; the rest count
// back from it, so "year" is the trailing twelve months including today.
export type DashboardRange = 'month' | 'threeMonths' | 'sixMonths' | 'year';

const RANGE_MONTHS_BACK: Record<DashboardRange, number> = {
  month: 0,
  threeMonths: 2,
  sixMonths: 5,
  year: 11,
};

@Component({
  selector: 'app-dashboard',
  imports: [UiTable, SalesDynamicsChart, OrdersByWarehouseChart],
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

  readonly range = signal<DashboardRange>('sixMonths');
  readonly salesDynamics = signal<SalesDynamicsPoint[]>([]);
  readonly isLoadingSalesDynamics = signal(true);
  readonly salesDynamicsError = signal<string | null>(null);
  readonly salesGrouping = signal<SalesGrouping>('month');

  readonly ordersByWarehouse = signal<OrdersByWarehouse[]>([]);
  readonly isLoadingOrdersByWarehouse = signal(true);
  readonly ordersByWarehouseError = signal<string | null>(null);

  readonly rangeOptions: { value: DashboardRange; label: string }[] = [
    { value: 'month', label: 'Поточний місяць' },
    { value: 'threeMonths', label: 'Останні 3 місяці' },
    { value: 'sixMonths', label: 'Останні 6 місяців' },
    { value: 'year', label: 'Останній рік' },
  ];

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
    this.loadCharts();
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

  // Each chart loads independently, so one failing endpoint never blanks the
  // other chart or the KPI cards.
  loadCharts(): void {
    // Compute the window once: both charts must query the identical range,
    // and two separate window() calls could straddle a millisecond tick.
    const window = this.window();
    this.loadSalesDynamics(window);
    this.loadOrdersByWarehouse(window);
  }

  loadSalesDynamics(window: { from: string; to: string } = this.window()): void {
    const { from, to } = window;
    this.isLoadingSalesDynamics.set(true);
    this.salesDynamicsError.set(null);
    this.analytics.getSalesDynamics(from, to, this.salesGrouping()).subscribe({
      next: (points) => {
        this.salesDynamics.set(points);
        this.isLoadingSalesDynamics.set(false);
      },
      error: () => {
        this.salesDynamics.set([]);
        this.salesDynamicsError.set('Не вдалося завантажити динаміку продажів.');
        this.isLoadingSalesDynamics.set(false);
      },
    });
  }

  loadOrdersByWarehouse(window: { from: string; to: string } = this.window()): void {
    const { from, to } = window;
    this.isLoadingOrdersByWarehouse.set(true);
    this.ordersByWarehouseError.set(null);
    this.analytics.getOrdersByWarehouse(from, to).subscribe({
      next: (rows) => {
        this.ordersByWarehouse.set(rows);
        this.isLoadingOrdersByWarehouse.set(false);
      },
      error: () => {
        this.ordersByWarehouse.set([]);
        this.ordersByWarehouseError.set('Не вдалося завантажити замовлення по складах.');
        this.isLoadingOrdersByWarehouse.set(false);
      },
    });
  }

  onRangeChange(event: Event): void {
    const value = (event.target as HTMLSelectElement).value as DashboardRange;
    if (!(value in RANGE_MONTHS_BACK)) {
      return;
    }
    this.range.set(value);
    // Day buckets stay readable only within a single month; longer windows
    // default to month buckets. The user can still override the toggle.
    this.salesGrouping.set(value === 'month' ? 'day' : 'month');
    this.loadCharts();
  }

  onSalesGroupingChange(grouping: SalesGrouping): void {
    this.salesGrouping.set(grouping);
    this.loadSalesDynamics();
  }

  // Inclusive window: first day of the earliest month at 00:00 UTC through now.
  private window(): { from: string; to: string } {
    const now = new Date();
    const from = new Date(
      Date.UTC(now.getUTCFullYear(), now.getUTCMonth() - RANGE_MONTHS_BACK[this.range()], 1),
    );
    return { from: from.toISOString(), to: now.toISOString() };
  }
}
