import { ComponentFixture, TestBed } from '@angular/core/testing';

import { UiChart } from './ui-chart';
import { getChartColors, withAlpha } from '../../../core/utils/chart-colors';
import { ThemeService } from '../../../core/services/theme.service';

describe('UiChart', () => {
  let fixture: ComponentFixture<UiChart>;
  let component: UiChart;

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [UiChart] }).compileComponents();
    fixture = TestBed.createComponent(UiChart);
    component = fixture.componentInstance;
  });

  it('shows the empty state when there is no data', async () => {
    await fixture.whenStable();
    const element: HTMLElement = fixture.nativeElement;
    expect(element.querySelector('.erp-chart-empty')?.textContent).toContain(
      'Немає даних для графіка.',
    );
    expect(element.querySelector('canvas')).toBeNull();
  });

  it('uses a custom empty message', async () => {
    component.emptyMessage = 'Ще немає продажів.';
    await fixture.whenStable();
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('Ще немає продажів.');
  });

  it('shows a skeleton while loading', async () => {
    component.loading = true;
    await fixture.whenStable();
    const element: HTMLElement = fixture.nativeElement;
    expect(element.querySelector('.erp-skeleton')).not.toBeNull();
    expect(element.querySelector('.erp-chart-empty')).toBeNull();
  });

  it('shows an inline error and skips the canvas', async () => {
    component.error = 'Не вдалося завантажити графік.';
    await fixture.whenStable();
    const element: HTMLElement = fixture.nativeElement;
    expect(element.querySelector('.erp-alert--error')?.textContent).toContain(
      'Не вдалося завантажити графік.',
    );
    expect(element.querySelector('canvas')).toBeNull();
  });

  it('exposes the palette for both themes', () => {
    const light = getChartColors(false);
    const dark = getChartColors(true);
    expect(light.line[0]).not.toEqual(dark.line[0]);
    expect(light.grid).not.toEqual(dark.grid);
  });

  it('adds an alpha channel to hex colours only', () => {
    expect(withAlpha('#2563eb', 0.5)).toBe('rgba(37, 99, 235, 0.5)');
    expect(withAlpha('rgba(1, 2, 3, 0.4)', 0.5)).toBe('rgba(1, 2, 3, 0.4)');
  });

  it('exposes the height as a CSS custom property so the stylesheet can cap it', async () => {
    component.height = 280;
    await fixture.whenStable();

    const chart = (fixture.nativeElement as HTMLElement).querySelector('.erp-chart') as HTMLElement;
    expect(chart.style.getPropertyValue('--erp-chart-height')).toBe('280px');
  });

  it('recolours the chart when the theme flips', async () => {
    const theme = TestBed.inject(ThemeService);
    expect(component.chartOptions().color).toBe(getChartColors(false).text);

    theme.setTheme('dark');
    await fixture.whenStable();

    expect(component.isDark()).toBe(true);
    expect(component.colors().grid).toBe(getChartColors(true).grid);
    expect(component.chartOptions().color).toBe(getChartColors(true).text);
  });
});
