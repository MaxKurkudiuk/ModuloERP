import { ChangeDetectionStrategy, Component } from '@angular/core';

// Stage 21.7 fills this page in: filters, customer table and the create/edit
// modal. The shell exists now so the lazy route compiles.
@Component({
  selector: 'app-customer-list',
  templateUrl: './customer-list.html',
  styleUrl: './customer-list.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CustomerList {}
