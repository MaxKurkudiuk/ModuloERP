import { ChangeDetectionStrategy, Component } from '@angular/core';

// Stage 21.7 fills this page in: header metrics, contact card, interactions
// timeline, order history and the loyalty ledger.
@Component({
  selector: 'app-customer-details',
  templateUrl: './customer-details.html',
  styleUrl: './customer-details.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CustomerDetails {}
