import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import type { ChartData, ChartOptions } from 'chart.js';
import { UiChart } from '../../../../shared/components/ui-chart/ui-chart';
import { formatMoney, formatQuantity } from '../../../../shared/utils/format';
import { OrdersByWarehouse } from '../../models/dashboard.models';

/**
 * Orders-by-warehouse doughnut chart (Stage 24). Presentational: the dashboard
 * fetches the aggregates, this component only shapes them for Chart.js.
 */
@Component({
  selector: 'app-orders-by-warehouse-chart',
  imports: [UiChart],
  templateUrl: './orders-by-warehouse-chart.html',
  styleUrl: './orders-by-warehouse-chart.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class OrdersByWarehouseChart {
  readonly rows = input<OrdersByWarehouse[]>([]);
  readonly loading = input(false);
  readonly error = input<string | null>(null);

  readonly chartData = computed<ChartData<'doughnut'>>(() => {
    const rows = this.rows();
    return {
      labels: rows.map((row) => row.warehouseName),
      datasets: [
        {
          label: 'Замовлення',
          data: rows.map((row) => row.orderCount),
        },
      ],
    };
  });

  readonly chartOptions = computed<ChartOptions>(() => {
    const rows = this.rows();
    return {
      cutout: '55%',
      plugins: {
        legend: { position: 'bottom' },
        tooltip: {
          callbacks: {
            label: (context) => {
              const row = rows[context.dataIndex];
              if (!row) {
                return '';
              }
              return `${formatQuantity(row.orderCount)} замовл. • ${formatMoney(row.revenue)}`;
            },
          },
        },
      },
    };
  });
}
