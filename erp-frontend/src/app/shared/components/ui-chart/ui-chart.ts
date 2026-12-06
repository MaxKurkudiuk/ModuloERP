import { ChangeDetectionStrategy, Component, Input, computed, inject, signal } from '@angular/core';
import { BaseChartDirective } from 'ng2-charts';
import type { ChartData, ChartDataset, ChartOptions, ChartType } from 'chart.js';
import { ThemeService } from '../../../core/services/theme.service';
import {
  ChartColors,
  chartColorAt,
  getChartColors,
  withAlpha,
} from '../../../core/utils/chart-colors';

export type ChartHeight = number | string;

const DEFAULT_HEIGHT = '320px';
const DEFAULT_EMPTY_MESSAGE = 'Немає даних для графіка.';
const EMPTY_DATA: ChartData = { labels: [], datasets: [] };

/**
 * Shared chart wrapper (Stage 24) around ng2-charts. It owns the theme-aware
 * defaults (axis/legend/tooltip colours, grid) and the loading/error/empty
 * states, while the caller supplies the chart type, data and extra options.
 * Palette colours are applied only where the dataset does not define its own,
 * so a chart can still override individual series.
 */
@Component({
  selector: 'app-ui-chart',
  imports: [BaseChartDirective],
  templateUrl: './ui-chart.html',
  styleUrl: './ui-chart.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class UiChart {
  private readonly theme = inject(ThemeService);

  @Input() id?: string;

  @Input()
  set type(value: ChartType) {
    this.typeState.set(value ?? 'line');
  }
  get type(): ChartType {
    return this.typeState();
  }

  @Input()
  set data(value: ChartData) {
    this.dataState.set(value ?? EMPTY_DATA);
  }
  get data(): ChartData {
    return this.dataState();
  }

  @Input()
  set options(value: ChartOptions) {
    this.optionsState.set(value ?? {});
  }
  get options(): ChartOptions {
    return this.optionsState();
  }

  @Input()
  set height(value: ChartHeight) {
    this.heightState.set(typeof value === 'number' ? `${value}px` : value || DEFAULT_HEIGHT);
  }
  get height(): string {
    return this.heightState();
  }

  @Input()
  set loading(value: boolean) {
    this.loadingState.set(value);
  }
  get loading(): boolean {
    return this.loadingState();
  }

  @Input()
  set error(value: string | null) {
    this.errorState.set(value);
  }
  get error(): string | null {
    return this.errorState();
  }

  @Input()
  set emptyMessage(value: string) {
    this.emptyMessageState.set(value || DEFAULT_EMPTY_MESSAGE);
  }
  get emptyMessage(): string {
    return this.emptyMessageState();
  }

  private readonly typeState = signal<ChartType>('line');
  private readonly dataState = signal<ChartData>(EMPTY_DATA);
  private readonly optionsState = signal<ChartOptions>({});
  private readonly heightState = signal<string>(DEFAULT_HEIGHT);
  private readonly loadingState = signal(false);
  private readonly errorState = signal<string | null>(null);
  private readonly emptyMessageState = signal<string>(DEFAULT_EMPTY_MESSAGE);

  readonly isDark = computed(() => this.theme.theme() === 'dark');
  readonly colors = computed(() => getChartColors(this.isDark()));

  readonly hasData = computed(() => {
    const data = this.dataState();
    const labels = data.labels ?? [];
    if (labels.length === 0) {
      return false;
    }
    return (data.datasets ?? []).some(
      (dataset) => Array.isArray(dataset.data) && dataset.data.length > 0,
    );
  });

  readonly chartData = computed<ChartData>(() => {
    const data = this.dataState();
    const type = this.typeState();
    const colors = this.colors();
    const isPie = type === 'pie' || type === 'doughnut';
    const isBar = type === 'bar';

    const datasets = (data.datasets ?? []).map((dataset, index) => {
      const palette = isPie ? colors.pie : isBar ? colors.bar : colors.line;
      const color = chartColorAt(palette, index);

      if (isPie) {
        return {
          ...dataset,
          backgroundColor: dataset.backgroundColor ?? palette,
          borderColor: dataset.borderColor ?? colors.pieBorder,
          borderWidth: dataset.borderWidth ?? 2,
        } as ChartDataset;
      }

      const base = {
        ...dataset,
        backgroundColor: dataset.backgroundColor ?? (isBar ? color : withAlpha(color, 0.16)),
        borderColor: dataset.borderColor ?? color,
      };

      if (isBar) {
        return base as ChartDataset;
      }

      // Point colours only exist on line/radar datasets; bar is handled above.
      const lineDataset = dataset as ChartDataset<'line'>;
      return {
        ...base,
        pointBackgroundColor: lineDataset.pointBackgroundColor ?? color,
        pointBorderColor: lineDataset.pointBorderColor ?? color,
      } as ChartDataset;
    });

    return { ...data, datasets };
  });

  readonly chartOptions = computed<ChartOptions>(() => {
    const colors = this.colors();
    return mergeChartOptions(defaultChartOptions(this.typeState(), colors), this.optionsState());
  });
}

/** Theme-aware defaults; caller options are deep-merged on top. */
function defaultChartOptions(type: ChartType, colors: ChartColors): ChartOptions {
  const isRadial = type === 'pie' || type === 'doughnut' || type === 'polarArea';
  const base: ChartOptions = {
    responsive: true,
    maintainAspectRatio: false,
    animation: { duration: 200 },
    color: colors.text,
    plugins: {
      legend: {
        display: true,
        labels: {
          color: colors.text,
          usePointStyle: true,
          boxWidth: 8,
          boxHeight: 8,
          padding: 16,
        },
      },
      tooltip: {
        backgroundColor: colors.tooltipBackground,
        titleColor: colors.tooltipText,
        bodyColor: colors.tooltipText,
        borderColor: colors.tooltipBorder,
        borderWidth: 1,
        padding: 10,
      },
    },
  };

  if (!isRadial) {
    base.scales = {
      x: {
        ticks: { color: colors.mutedText },
        grid: { color: colors.grid, drawTicks: false },
        border: { color: colors.grid },
      },
      y: {
        beginAtZero: true,
        ticks: { color: colors.mutedText },
        grid: { color: colors.grid, drawTicks: false },
        border: { color: colors.grid },
      },
    };
  }

  return base;
}

/**
 * Deep-merges plain objects and replaces everything else (arrays, primitives,
 * functions). Chart.js options are nested, so a shallow spread would drop the
 * themed axis/tooltip colours as soon as a caller passes `scales`.
 */
function mergeChartOptions(base: ChartOptions, override: ChartOptions): ChartOptions {
  return mergeObjects(
    base as Record<string, unknown>,
    override as Record<string, unknown>,
  ) as ChartOptions;
}

function mergeObjects(
  base: Record<string, unknown>,
  override: Record<string, unknown>,
): Record<string, unknown> {
  const result: Record<string, unknown> = { ...base };
  for (const [key, value] of Object.entries(override)) {
    const current = result[key];
    result[key] =
      isPlainObject(current) && isPlainObject(value) ? mergeObjects(current, value) : value;
  }
  return result;
}

function isPlainObject(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}
