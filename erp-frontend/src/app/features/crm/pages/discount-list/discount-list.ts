import { ChangeDetectionStrategy, Component } from '@angular/core';

// Stage 21.8 fills this page in: the Admin-only discount rule table and modal.
@Component({
  selector: 'app-discount-list',
  templateUrl: './discount-list.html',
  styleUrl: './discount-list.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DiscountList {}
