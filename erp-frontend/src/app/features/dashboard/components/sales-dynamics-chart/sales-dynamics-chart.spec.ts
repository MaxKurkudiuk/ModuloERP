import { ComponentFixture, TestBed } from '@angular/core/testing';

import { SalesDynamicsChart } from './sales-dynamics-chart';
import { SalesDynamicsPoint } from '../../models/dashboard.models';

const POINTS: SalesDynamicsPoint[] = [
  { period: '2026-09', ordersCount: 2, revenue: 2500 },
  { period: '2026-10', ordersCount: 5, revenue: 25999.5 },
];

describe('SalesDynamicsChart', () => {
  let fixture: ComponentFixture<SalesDynamicsChart>;
  let component: SalesDynamicsChart;

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [SalesDynamicsChart] }).compileComponents();
    fixture = TestBed.createComponent(SalesDynamicsChart);
    component = fixture.componentInstance;
  });

  it('renders the Ukrainian heading and grouping select', async () => {
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;

    expect(element.querySelector('#heading-sales-dynamics')?.textContent).toContain(
      'Динаміка продажів',
    );
    expect(element.querySelector('#select-sales-grouping')).not.toBeNull();
  });

  it('shows the empty state when there are no points', async () => {
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;

    expect(element.querySelector('#empty-chart-sales-dynamics')?.textContent).toContain(
      'Немає продажів за обраний період.',
    );
    expect(element.querySelector('canvas')).toBeNull();
  });

  it('shows a skeleton while loading', async () => {
    fixture.componentRef.setInput('loading', true);
    await fixture.whenStable();

    expect(
      (fixture.nativeElement as HTMLElement).querySelector('#loading-chart-sales-dynamics'),
    ).not.toBeNull();
  });

  it('shows the inline error instead of the chart', async () => {
    fixture.componentRef.setInput('error', 'Не вдалося завантажити динаміку продажів.');
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;

    expect(element.querySelector('#error-chart-sales-dynamics')?.textContent).toContain(
      'Не вдалося завантажити динаміку продажів.',
    );
    expect(element.querySelector('canvas')).toBeNull();
  });

  it('emits the selected grouping', async () => {
    await fixture.whenStable();
    const emitted: string[] = [];
    component.groupingChange.subscribe((value) => emitted.push(value));

    const select = (fixture.nativeElement as HTMLElement).querySelector(
      '#select-sales-grouping',
    ) as HTMLSelectElement;
    select.value = 'month';
    select.dispatchEvent(new Event('change'));

    expect(emitted).toEqual(['month']);
  });

  it('builds the chart data and formats UTC period labels', () => {
    fixture.componentRef.setInput('points', POINTS);

    const data = component.chartData();
    expect(data.labels).toEqual(['вер. 2026 р.', 'жовт. 2026 р.']);
    expect(data.datasets[0].data).toEqual([2500, 25999.5]);
    expect(component.formatPeriod('2026-10-05')).toBe('05.10');
    expect(component.formatPeriod('unknown')).toBe('unknown');
  });

  it('includes the order count in the tooltip label', () => {
    fixture.componentRef.setInput('points', POINTS);
    const label = component.chartOptions().plugins?.tooltip?.callbacks?.label;

    expect(typeof label).toBe('function');
    const text = (label as (context: { dataIndex: number }) => string)({ dataIndex: 1 });
    expect(text).toContain('₴');
    expect(text).toContain('5');
    expect(text).toContain('замовл.');
  });
});
