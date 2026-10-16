import { Routes } from '@angular/router';
import { MovementList } from './pages/movement-list/movement-list';

export const MOVEMENTS_ROUTES: Routes = [
  { path: '', title: 'Історія операцій', component: MovementList },
];
