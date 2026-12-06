import { ComponentFixture, TestBed } from '@angular/core/testing';

import { OrdersByWarehouseChart } from './orders-by-warehouse-chart';
import { OrdersByWarehouse } from '../../models/dashboard.models';

const ROWS: OrdersByWarehouse[] = [
  { warehouseId: 1, warehouseName: 'Головний', orderCount: 4, revenue: 1200 },
  { warehouseId: 2, warehouseName: 'Південний', orderCount: 2, revenue: 800.5 },
];

describe('OrdersByWarehouseChart', () => {
  let fixture: ComponentFixture<OrdersByWarehouseChart>;
  let component: OrdersByWarehouseChart;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [OrdersByWarehouseChart],
    }).compileComponents();
    fixture = TestBed.createComponent(OrdersByWarehouseChart);
    component = fixture.componentInstance;
  });

  it('renders the Ukrainian heading', async () => {
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;

    expect(element.querySelector('#heading-orders-by-warehouse')?.textContent).toContain(
      'Замовлення по складах',
    );
  });

  it('shows the empty state when there are no rows', async () => {
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;

    expect(element.querySelector('#empty-chart-orders-by-warehouse')?.textContent).toContain(
      'Немає замовлень за обраний період.',
    );
    expect(element.querySelector('canvas')).toBeNull();
  });

  it('shows a skeleton while loading', async () => {
    fixture.componentRef.setInput('loading', true);
    await fixture.whenStable();

    expect(
      (fixture.nativeElement as HTMLElement).querySelector('#loading-chart-orders-by-warehouse'),
    ).not.toBeNull();
  });

  it('shows the inline error instead of the chart', async () => {
    fixture.componentRef.setInput('error', 'Не вдалося завантажити замовлення по складах.');
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;

    expect(element.querySelector('#error-chart-orders-by-warehouse')?.textContent).toContain(
      'Не вдалося завантажити замовлення по складах.',
    );
    expect(element.querySelector('canvas')).toBeNull();
  });

  it('maps the warehouses to doughnut labels and counts', () => {
    fixture.componentRef.setInput('rows', ROWS);

    const data = component.chartData();
    expect(data.labels).toEqual(['Головний', 'Південний']);
    expect(data.datasets[0].data).toEqual([4, 2]);
  });

  it('includes the revenue in the tooltip label', () => {
    fixture.componentRef.setInput('rows', ROWS);
    const label = component.chartOptions().plugins?.tooltip?.callbacks?.label;

    expect(typeof label).toBe('function');
    const text = (label as (context: { dataIndex: number }) => string)({ dataIndex: 1 });
    expect(text).toContain('2');
    expect(text).toContain('замовл.');
    expect(text).toContain('₴');
  });
});
