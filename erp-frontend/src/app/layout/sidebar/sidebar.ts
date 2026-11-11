import { Component, computed, inject } from '@angular/core';
import { RouterLink, RouterLinkActive } from '@angular/router';
import { AuthService } from '../../core/services/auth.service';

@Component({
  selector: 'app-sidebar',
  imports: [RouterLink, RouterLinkActive],
  templateUrl: './sidebar.html',
  styleUrl: './sidebar.css',
})
export class Sidebar {
  private readonly auth = inject(AuthService);

  readonly isAdminOrManager = computed(() => {
    const role = Number(this.auth.currentUser()?.role);
    return role === 0 || role === 1; // 0 = Admin, 1 = Manager
  });
}
