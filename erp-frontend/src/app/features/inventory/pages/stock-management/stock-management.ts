import { ChangeDetectionStrategy, Component } from '@angular/core';

@Component({
  selector: 'app-stock-management',
  imports: [],
  templateUrl: './stock-management.html',
  styleUrl: './stock-management.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class StockManagement {}
