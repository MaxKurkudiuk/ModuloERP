import { Routes } from '@angular/router';
import { CustomerDetails } from './pages/customer-details/customer-details';
import { CustomerList } from './pages/customer-list/customer-list';
import { DiscountList } from './pages/discount-list/discount-list';

// Mounted lazily under /crm by app.routes.ts. Static paths precede the ':id'
// card so /crm/discounts is never swallowed by the customer route.
export const CRM_ROUTES: Routes = [
  { path: '', title: 'Клієнти', component: CustomerList },
  { path: 'discounts', title: 'Правила знижок', component: DiscountList },
  { path: ':id', title: 'Картка клієнта', component: CustomerDetails },
];
