import { Routes } from '@angular/router';
import { WarehouseList } from './pages/warehouse-list/warehouse-list';
import { StockManagement } from './pages/stock-management/stock-management';

export const INVENTORY_ROUTES: Routes = [
  { path: '', component: WarehouseList },
  { path: ':id/stocks', component: StockManagement },
];
