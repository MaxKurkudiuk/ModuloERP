import { Routes } from '@angular/router';
import { WarehouseList } from './pages/warehouse-list/warehouse-list';
import { StockManagement } from './pages/stock-management/stock-management';

export const INVENTORY_ROUTES: Routes = [
  { path: '', title: 'Склади', component: WarehouseList },
  { path: ':id/stocks', title: 'Залишки складу', component: StockManagement },
];
