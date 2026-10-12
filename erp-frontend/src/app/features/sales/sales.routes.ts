import { Routes } from '@angular/router';
import { OrderCreate } from './pages/order-create/order-create';
import { OrderList } from './pages/order-list/order-list';

export const SALES_ROUTES: Routes = [
  { path: '', title: 'Продажі', component: OrderList },
  { path: 'create', title: 'Нове замовлення', component: OrderCreate },
];
