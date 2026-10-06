import { Component } from '@angular/core';
import { FormControl, Validators } from '@angular/forms';
import { UiButton } from '../../shared/components/ui-button/ui-button';
import { TableColumn, UiTable } from '../../shared/components/ui-table/ui-table';
import { UiModal } from '../../shared/components/ui-modal/ui-modal';
import { UiInput } from '../../shared/components/ui-input/ui-input';

@Component({
  selector: 'app-dashboard',
  imports: [UiButton, UiTable, UiModal, UiInput],
  templateUrl: './dashboard.html',
  styleUrl: './dashboard.css',
})
export class Dashboard {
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

  openModal(): void {
    this.showModal = true;
  }
}
