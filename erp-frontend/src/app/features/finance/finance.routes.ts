import { Routes } from '@angular/router';
import { FinanceList } from './pages/invoice-list/invoice-list';
import { InvoiceDetail } from './pages/invoice-detail/invoice-detail';
import { TransactionsList } from './pages/transactions/transactions';
import { FinanceSummary } from './pages/summary/summary';
import { RatesList } from './pages/rates/rates';

export const FINANCE_ROUTES: Routes = [
  { path: '', title: 'Рахунки', component: FinanceList },
  { path: 'invoices/:id', title: 'Рахунок', component: InvoiceDetail },
  { path: 'transactions', title: 'Операції', component: TransactionsList },
  { path: 'summary', title: 'Звіт про прибуток', component: FinanceSummary },
  { path: 'rates', title: 'Курси валют', component: RatesList },
];
