import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import type { ChartData, ChartOptions } from 'chart.js';
import { UiChart } from '../../../../shared/components/ui-chart/ui-chart';
import { formatMoney, formatQuantity } from '../../../../shared/utils/format';
import { SalesDynamicsPoint } from '../../models/dashboard.models';

export type SalesGrouping = 'day' | 'month';

/**
 * Sales-dynamics line chart (Stage 24). Presentational: the dashboard owns the
 * HTTP calls and the window, this component renders the points and asks the
 * parent to reload when the day/month grouping changes.
 */
@Component({
  selector: 'app-sales-dynamics-chart',
  imports: [UiChart],
  templateUrl: './sales-dynamics-chart.html',
  styleUrl: './sales-dynamics-chart.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SalesDynamicsChart {
  readonly points = input<SalesDynamicsPoint[]>([]);
  readonly grouping = input<SalesGrouping>('day');
  readonly loading = input(false);
  readonly error = input<string | null>(null);

  readonly groupingChange = output<SalesGrouping>();

  // Bucket labels are formatted in UTC: `period` comes from the API as a UTC
  // date and a local-zone formatter would shift it a day west of Greenwich.
  private readonly monthLabel = new Intl.DateTimeFormat('uk-UA', {
    month: 'short',
    year: 'numeric',
    timeZone: 'UTC',
  });
  private readonly dayLabel = new Intl.DateTimeFormat('uk-UA', {
    day: '2-digit',
    month: '2-digit',
    timeZone: 'UTC',
  });

  readonly chartData = computed<ChartData<'line'>>(() => {
    const points = this.points();
    return {
      labels: points.map((point) => this.formatPeriod(point.period)),
      datasets: [
        {
          label: 'Виручка',
          data: points.map((point) => point.revenue),
          tension: 0.3,
          fill: true,
        },
      ],
    };
  });

  // Chart.js narrows options per chart type and `ChartOptions<'line'>` is not
  // assignable to the wrapper's default `ChartOptions`, so the computed is
  // typed with the shared shape while the literal still gets checked.
  readonly chartOptions = computed<ChartOptions>(() => {
    const points = this.points();
    return {
      plugins: {
        tooltip: {
          callbacks: {
            label: (context) => {
              const point = points[context.dataIndex];
              if (!point) {
                return '';
              }
              return `${formatMoney(point.revenue)} • ${formatQuantity(point.ordersCount)} замовл.`;
            },
          },
        },
      },
      scales: {
        x: { ticks: { maxRotation: 45, autoSkip: true } },
      },
    };
  });

  onGroupingChange(event: Event): void {
    const value = (event.target as HTMLSelectElement).value;
    if (value === 'day' || value === 'month') {
      this.groupingChange.emit(value);
    }
  }

  // "2026-10" → "жовт. 2026", "2026-10-01" → "01.10". Unknown shapes pass
  // through untouched so a future API change degrades instead of throwing.
  formatPeriod(period: string): string {
    const parts = period.split('-').map(Number);
    if (parts.length === 2 && parts.every(Number.isFinite)) {
      return this.monthLabel.format(new Date(Date.UTC(parts[0], parts[1] - 1, 1)));
    }
    if (parts.length === 3 && parts.every(Number.isFinite)) {
      return this.dayLabel.format(new Date(Date.UTC(parts[0], parts[1] - 1, parts[2])));
    }
    return period;
  }
}
