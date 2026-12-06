/**
 * Chart palette (Stage 24): one source of colours for line, bar and pie/doughnut
 * charts in both themes. Components call `getChartColors(isDark)` instead of
 * hardcoding hex values, so switching the theme recolours every chart.
 */
export interface ChartColors {
  /** Line-chart series colours, in order. */
  line: readonly string[];
  /** Bar-chart series colours, in order. */
  bar: readonly string[];
  /** Pie/doughnut segment colours, in order. */
  pie: readonly string[];
  /** Axis labels, legend labels and tooltip text. */
  text: string;
  /** Axis tick labels. */
  mutedText: string;
  /** Chart grid lines and axis borders. */
  grid: string;
  tooltipBackground: string;
  tooltipText: string;
  tooltipBorder: string;
  /** Separator between pie/doughnut segments (matches the card surface). */
  pieBorder: string;
}

const LIGHT: ChartColors = {
  line: ['#2563eb', '#0d9488', '#d97706', '#7c3aed', '#db2777', '#16a34a'],
  bar: ['#3b82f6', '#14b8a6', '#f59e0b', '#8b5cf6', '#ec4899', '#22c55e'],
  pie: ['#2563eb', '#0d9488', '#d97706', '#7c3aed', '#db2777', '#16a34a', '#4f46e5', '#dc2626'],
  text: '#334155',
  mutedText: '#64748b',
  grid: 'rgba(148, 163, 184, 0.28)',
  tooltipBackground: '#0f172a',
  tooltipText: '#f8fafc',
  tooltipBorder: 'rgba(148, 163, 184, 0.35)',
  pieBorder: '#ffffff',
};

const DARK: ChartColors = {
  line: ['#60a5fa', '#2dd4bf', '#fbbf24', '#a78bfa', '#f472b6', '#4ade80'],
  bar: ['#60a5fa', '#2dd4bf', '#fbbf24', '#a78bfa', '#f472b6', '#4ade80'],
  pie: ['#60a5fa', '#2dd4bf', '#fbbf24', '#a78bfa', '#f472b6', '#4ade80', '#818cf8', '#f87171'],
  text: '#e2e8f0',
  mutedText: '#94a3b8',
  grid: 'rgba(148, 163, 184, 0.22)',
  tooltipBackground: '#f8fafc',
  tooltipText: '#0f172a',
  tooltipBorder: 'rgba(148, 163, 184, 0.45)',
  pieBorder: '#111827',
};

/** Returns the palette for the active theme. */
export function getChartColors(isDark: boolean): ChartColors {
  return isDark ? DARK : LIGHT;
}

/** Picks a palette colour by series/segment index, wrapping around. */
export function chartColorAt(palette: readonly string[], index: number): string {
  return palette[index % palette.length];
}

/**
 * Adds an alpha channel to a `#rrggbb` colour. Anything else is returned
 * unchanged, so a caller-supplied `rgba()`/named colour still works.
 */
export function withAlpha(hex: string, alpha: number): string {
  const normalized = hex.replace('#', '');
  if (normalized.length !== 6 || !/^[0-9a-f]{6}$/i.test(normalized)) {
    return hex;
  }
  const red = parseInt(normalized.slice(0, 2), 16);
  const green = parseInt(normalized.slice(2, 4), 16);
  const blue = parseInt(normalized.slice(4, 6), 16);
  return `rgba(${red}, ${green}, ${blue}, ${alpha})`;
}
