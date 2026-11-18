import { ChangeDetectionStrategy, Component } from '@angular/core';

// Stage 20.8 fills this page in: order builder with price autofill.
@Component({
  selector: 'app-purchase-order-create',
  templateUrl: './purchase-order-create.html',
  styleUrl: './purchase-order-create.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PurchaseOrderCreate {}
