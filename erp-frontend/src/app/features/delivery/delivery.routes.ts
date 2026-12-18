import { Routes } from '@angular/router';
import { ShipmentList } from './pages/shipment-list/shipment-list';

export const DELIVERY_ROUTES: Routes = [
  { path: '', title: 'Доставка', component: ShipmentList },
];
