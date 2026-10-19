import { Routes } from '@angular/router';
import { UserProfile } from './pages/user-profile/user-profile';

export const PROFILE_ROUTES: Routes = [
  { path: '', title: 'Мій профіль', component: UserProfile },
];
