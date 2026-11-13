import { Component, Input } from '@angular/core';

export interface TableColumn {
  key: string;
  label: string;
  type?: string;
  align?: 'left' | 'center' | 'right';
}

// Optional per-row class (e.g. alert highlighting); defaults to no extra class.
export type TableRowClass = (row: Record<string, unknown>) => string;

@Component({
  selector: 'app-ui-table',
  imports: [],
  templateUrl: './ui-table.html',
  styleUrl: './ui-table.css',
})
export class UiTable {
  @Input() data: Record<string, unknown>[] = [];
  @Input() columns: TableColumn[] = [];
  @Input() id?: string;
  @Input() showActions = false;
  @Input() rowClass: TableRowClass = () => '';

  get columnCount(): number {
    return this.columns.length + (this.showActions ? 1 : 0);
  }

  // Explicit align wins; numbers default right, everything else left.
  // Full class literals — Tailwind cannot see interpolated names.
  cellAlign(col: TableColumn): string {
    const align = col.align ?? (col.type === 'number' ? 'right' : 'left');
    if (align === 'center') {
      return 'text-center';
    }
    return align === 'right' ? 'text-right' : 'text-left';
  }

  formatCell(value: unknown, type?: string): string {
    if (value === null || value === undefined) {
      return '—';
    }
    if (type === 'date') {
      const date = value instanceof Date ? value : new Date(String(value));
      return isNaN(date.getTime()) ? String(value) : date.toLocaleDateString();
    }
    return String(value);
  }
}
