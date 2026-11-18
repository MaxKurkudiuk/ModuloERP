import { ChangeDetectionStrategy, Component } from '@angular/core';

// Stage 20.7 fills this page in: terms card and price list.
@Component({
  selector: 'app-supplier-details',
  templateUrl: './supplier-details.html',
  styleUrl: './supplier-details.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SupplierDetails {}
