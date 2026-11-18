import { ChangeDetectionStrategy, Component } from '@angular/core';

// Stage 20.7 fills this page in: supplier table, search and the create/edit modal.
@Component({
  selector: 'app-supplier-list',
  templateUrl: './supplier-list.html',
  styleUrl: './supplier-list.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SupplierList {}
