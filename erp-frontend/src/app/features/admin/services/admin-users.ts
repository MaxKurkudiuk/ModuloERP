import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { ApiService } from '../../../core/services/api.service';
import {
  PagedResult,
  UpdateUserRoleRequest,
  UserDetails,
  UserListItem,
  UserQuery,
  UserRole,
} from '../models/user.models';

// Admin user management (Stage 25). Every endpoint is Admin-only on the API;
// the route guard added in Stage 25 Step 5 only hides the UI.
@Injectable({
  providedIn: 'root',
})
export class AdminUsersService {
  private readonly api = inject(ApiService);

  getUsers(query: UserQuery = {}): Observable<PagedResult<UserListItem>> {
    return this.api.get<PagedResult<UserListItem>>('users', {
      search: query.search,
      status: query.status,
      role: query.role,
      page: query.page,
      pageSize: query.pageSize,
    });
  }

  activate(id: number): Observable<UserDetails> {
    return this.api.patch<UserDetails>(`users/${id}/activate`, {});
  }

  block(id: number): Observable<UserDetails> {
    return this.api.patch<UserDetails>(`users/${id}/block`, {});
  }

  unblock(id: number): Observable<UserDetails> {
    return this.api.patch<UserDetails>(`users/${id}/unblock`, {});
  }

  updateRole(id: number, role: UserRole): Observable<UserDetails> {
    const request: UpdateUserRoleRequest = { role };
    return this.api.patch<UserDetails>(`users/${id}/role`, request);
  }
}
