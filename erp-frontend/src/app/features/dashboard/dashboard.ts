import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { FormControl, Validators } from '@angular/forms';
import { UiButton } from '../../shared/components/ui-button/ui-button';
import { TableColumn, UiTable } from '../../shared/components/ui-table/ui-table';
import { UiModal } from '../../shared/components/ui-modal/ui-modal';
import { UiInput } from '../../shared/components/ui-input/ui-input';
import { AnalyticsSummary } from './models/dashboard.models';
import { AnalyticsService } from './services/analytics';

@Component({
  selector: 'app-dashboard',
  imports: [UiButton, UiTable, UiModal, UiInput],
  templateUrl: './dashboard.html',
  styleUrl: './dashboard.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class Dashboard implements OnInit {
  private readonly analytics = inject(AnalyticsService);

  readonly summary = signal<AnalyticsSummary | null>(null);
  readonly isLoadingSummary = signal(true);
  readonly summaryError = signal<string | null>(null);

  showModal = false;
  nameControl = new FormControl('', {
    validators: [Validators.required, Validators.minLength(3)],
  });

  tableColumns: TableColumn[] = [
    { key: 'code', label: 'Код' },
    { key: 'name', label: 'Назва' },
    { key: 'type', label: 'Тип' },
    { key: 'price', label: 'Ціна', type: 'number' },
  ];

  tableData: Record<string, unknown>[] = [
    { code: 'SKU-001', name: 'Ноутбук', type: 'Product', price: 25999 },
    { code: 'SKU-002', name: 'Консультація', type: 'Service', price: 1500 },
    { code: 'SKU-003', name: 'Монітор', type: 'Product', price: 8900 },
  ];

  ngOnInit(): void {
    this.loadSummary();
  }

  loadSummary(): void {
    this.isLoadingSummary.set(true);
    this.summaryError.set(null);
    this.analytics.getSummary().subscribe({
      next: (summary) => {
        this.summary.set(summary);
        this.isLoadingSummary.set(false);
      },
      error: () => {
        this.summary.set(null);
        this.summaryError.set('Не вдалося завантажити метрики.');
        this.isLoadingSummary.set(false);
      },
    });
  }

  openModal(): void {
    this.showModal = true;
  }
}
