import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Observable, of, throwError } from 'rxjs';

import { Dashboard } from './dashboard';
import {
  AnalyticsSummary,
  LowStockItem,
  OrdersByWarehouse,
  SalesDynamicsPoint,
} from './models/dashboard.models';
import { AnalyticsService } from './services/analytics';

const SUMMARY: AnalyticsSummary = {
  itemsCount: 4,
  warehousesCount: 2,
  activeOrdersThisMonth: 7,
};

const LOW_STOCK: LowStockItem[] = [
  {
    itemId: 4,
    itemCode: 'SKU-001',
    itemName: 'Ноутбук',
    warehouseId: 1,
    warehouseName: 'Main',
    quantity: 0,
  },
];

describe('Dashboard', () => {
  let component: Dashboard;
  let fixture: ComponentFixture<Dashboard>;
  let lastSalesQuery: { from?: string; to?: string; groupBy?: string } | null;
  let lastWarehouseQuery: { from?: string; to?: string } | null;
  let analyticsStub: {
    getSummary: () => Observable<AnalyticsSummary>;
    getLowStock: () => Observable<LowStockItem[]>;
    getSalesDynamics: (
      from?: string,
      to?: string,
      groupBy?: 'day' | 'month',
    ) => Observable<SalesDynamicsPoint[]>;
    getOrdersByWarehouse: (from?: string, to?: string) => Observable<OrdersByWarehouse[]>;
  };

  beforeEach(async () => {
    lastSalesQuery = null;
    lastWarehouseQuery = null;
    analyticsStub = {
      getSummary: () => of({ ...SUMMARY }),
      getLowStock: () => of(LOW_STOCK.map((r) => ({ ...r }))),
      getSalesDynamics: (from, to, groupBy) => {
        lastSalesQuery = { from, to, groupBy };
        return of([]);
      },
      getOrdersByWarehouse: (from, to) => {
        lastWarehouseQuery = { from, to };
        return of([]);
      },
    };
    await TestBed.configureTestingModule({
      imports: [Dashboard],
      providers: [{ provide: AnalyticsService, useValue: analyticsStub }],
    }).compileComponents();

    fixture = TestBed.createComponent(Dashboard);
    component = fixture.componentInstance;
    await fixture.whenStable();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('loads the KPI summary on init', () => {
    expect(component.summary()).toEqual(SUMMARY);
    expect(component.isLoadingSummary()).toBe(false);
    expect(component.summaryError()).toBeNull();
  });

  it('shows an inline error when metrics are unreachable', () => {
    analyticsStub.getSummary = () => throwError(() => new Error('offline'));

    component.loadSummary();

    expect(component.summary()).toBeNull();
    expect(component.summaryError()).toBe('Не вдалося завантажити метрики.');
    expect(component.isLoadingSummary()).toBe(false);
  });

  it('renders no test playground, only the warnings block', () => {
    fixture.detectChanges();
    const text = (fixture.nativeElement as HTMLElement).textContent ?? '';

    expect(text).not.toContain('Тест спільного шару');
    expect(text).not.toContain('Відкрити модалку');
    expect(text).toContain('Критичні залишки (Потребують оприбуткування)');
  });

  it('loads low-stock warnings on init', () => {
    expect(component.lowStock()).toHaveLength(1);
    expect(component.lowStockRows()).toEqual([
      {
        itemCode: 'SKU-001',
        itemName: 'Ноутбук',
        warehouseName: 'Main',
        quantity: 0,
      },
    ]);
    expect(component.isLoadingLowStock()).toBe(false);
  });

  it('highlights depleted positions with a red row', () => {
    expect(component.lowStockRowClass({ quantity: 0 })).toBe('bg-red-50');
    expect(component.lowStockRowClass({ quantity: 3 })).toBe('');
  });

  it('shows an inline error when warnings are unreachable', () => {
    analyticsStub.getLowStock = () => throwError(() => new Error('offline'));

    component.loadLowStock();

    expect(component.lowStockError()).toBe('Не вдалося завантажити критичні залишки.');
    expect(component.isLoadingLowStock()).toBe(false);
  });

  it('loads both charts on init with the default six-month window', () => {
    expect(component.range()).toBe('sixMonths');
    expect(component.salesGrouping()).toBe('month');
    expect(lastSalesQuery).not.toBeNull();
    expect(lastSalesQuery?.groupBy).toBe('month');
    expect(lastSalesQuery?.from).toMatch(/^\d{4}-\d{2}-01T00:00:00\.000Z$/);
    expect(lastSalesQuery?.to).toMatch(/Z$/);
    expect(lastWarehouseQuery?.from).toBe(lastSalesQuery?.from);
    expect(lastWarehouseQuery?.to).toBe(lastSalesQuery?.to);
    expect(component.isLoadingSalesDynamics()).toBe(false);
    expect(component.isLoadingOrdersByWarehouse()).toBe(false);
  });

  it('switches the current-month range to day buckets', () => {
    component.onRangeChange({ target: { value: 'month' } } as unknown as Event);

    expect(component.range()).toBe('month');
    expect(component.salesGrouping()).toBe('day');
    expect(lastSalesQuery?.groupBy).toBe('day');
  });

  it('reloads only sales dynamics when the grouping changes', () => {
    let warehouseCalls = 0;
    analyticsStub.getOrdersByWarehouse = () => {
      warehouseCalls++;
      return of([]);
    };

    component.onSalesGroupingChange('day');

    expect(component.salesGrouping()).toBe('day');
    expect(lastSalesQuery?.groupBy).toBe('day');
    expect(warehouseCalls).toBe(0);
  });

  it('keeps the other charts when one endpoint fails', () => {
    analyticsStub.getSalesDynamics = () => throwError(() => new Error('offline'));

    component.loadSalesDynamics();

    expect(component.salesDynamics()).toEqual([]);
    expect(component.salesDynamicsError()).toBe('Не вдалося завантажити динаміку продажів.');
    expect(component.isLoadingSalesDynamics()).toBe(false);
    expect(component.summary()).toEqual(SUMMARY);
    expect(component.lowStock()).toHaveLength(1);
  });

  it('renders both chart cards with their empty states', () => {
    fixture.detectChanges();
    const element = fixture.nativeElement as HTMLElement;

    expect(element.querySelector('#heading-sales-dynamics')?.textContent).toContain(
      'Динаміка продажів',
    );
    expect(element.querySelector('#heading-orders-by-warehouse')?.textContent).toContain(
      'Замовлення по складах',
    );
    expect(element.querySelector('#empty-chart-sales-dynamics')?.textContent).toContain(
      'Немає продажів за обраний період.',
    );
    expect(element.querySelector('#empty-chart-orders-by-warehouse')?.textContent).toContain(
      'Немає замовлень за обраний період.',
    );
    expect(element.querySelector('canvas')).toBeNull();
  });
});
