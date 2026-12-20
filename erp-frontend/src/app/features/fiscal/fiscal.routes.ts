import { Routes } from '@angular/router';
import { FiscalReceiptList } from './pages/fiscal-receipt-list/fiscal-receipt-list';

export const FISCAL_ROUTES: Routes = [
  { path: '', title: 'Фіскалізація', component: FiscalReceiptList },
];
