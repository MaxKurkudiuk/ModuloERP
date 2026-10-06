import { Component, Input } from '@angular/core';

export interface TableColumn {
  key: string;
  label: string;
  type?: string;
}

@Component({
  selector: 'app-ui-table',
  imports: [],
  templateUrl: './ui-table.html',
  styleUrl: './ui-table.css',
})
export class UiTable {
  @Input() data: Record<string, unknown>[] = [];
  @Input() columns: TableColumn[] = [];
  @Input() showActions = false;

  get columnCount(): number {
    return this.columns.length + (this.showActions ? 1 : 0);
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
