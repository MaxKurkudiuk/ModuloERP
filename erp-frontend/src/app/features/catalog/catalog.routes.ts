import { Routes } from '@angular/router';
import { ItemList } from './pages/item-list/item-list';

export const CATALOG_ROUTES: Routes = [
  { path: '', title: 'Товари', component: ItemList },
];
