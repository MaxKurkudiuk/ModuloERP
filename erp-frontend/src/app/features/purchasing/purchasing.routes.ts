import { Routes } from '@angular/router';
import { PurchaseOrderCreate } from './pages/purchase-order-create/purchase-order-create';
import { PurchaseOrderList } from './pages/purchase-order-list/purchase-order-list';
import { ReorderRules } from './pages/reorder-rules/reorder-rules';
import { SupplierDetails } from './pages/supplier-details/supplier-details';
import { SupplierList } from './pages/supplier-list/supplier-list';

export const PURCHASING_ROUTES: Routes = [
  { path: '', redirectTo: 'orders', pathMatch: 'full' },
  // Listed before 'orders' so the more specific path wins on inspection.
  { path: 'orders/create', title: 'Нове замовлення на закупівлю', component: PurchaseOrderCreate },
  { path: 'orders/:id/edit', title: 'Редагування замовлення на закупівлю', component: PurchaseOrderCreate },
  { path: 'orders', title: 'Замовлення на закупівлю', component: PurchaseOrderList },
  { path: 'suppliers', title: 'Постачальники', component: SupplierList },
  { path: 'suppliers/:id', title: 'Постачальник', component: SupplierDetails },
  { path: 'reorder', title: 'Поповнення запасів', component: ReorderRules },
];
