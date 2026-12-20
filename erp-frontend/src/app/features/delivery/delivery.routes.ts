import { Routes } from '@angular/router';
import { ShipmentDetailsPage } from './pages/shipment-details/shipment-details';
import { ShipmentList } from './pages/shipment-list/shipment-list';

export const DELIVERY_ROUTES: Routes = [
  { path: '', title: 'Доставка', component: ShipmentList },
  { path: ':id', title: 'ТТН', component: ShipmentDetailsPage },
];
