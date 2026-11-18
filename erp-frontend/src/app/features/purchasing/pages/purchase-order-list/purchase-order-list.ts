import { ChangeDetectionStrategy, Component } from '@angular/core';

// Stage 20.8 fills this page in: list, filters and row actions.
@Component({
  selector: 'app-purchase-order-list',
  templateUrl: './purchase-order-list.html',
  styleUrl: './purchase-order-list.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PurchaseOrderList {}
