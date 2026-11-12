import { Component, computed, inject, signal } from '@angular/core';
import { Router, RouterLink, RouterLinkActive } from '@angular/router';
import { AuthService } from '../../core/services/auth.service';

@Component({
  selector: 'app-sidebar',
  imports: [RouterLink, RouterLinkActive],
  templateUrl: './sidebar.html',
  styleUrl: './sidebar.css',
})
export class Sidebar {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);

  readonly isAdminOrManager = computed(() => {
    const role = this.auth.currentUser()?.role;
    return role === 'Admin' || role === 'Manager';
  });

  readonly isFinanceOpen = signal(false);

  constructor() {
    // Close the Finance submenu when navigating to any other top-level section.
    this.router.events.subscribe(() => {
      const url = this.router.url;
      if (!url.startsWith('/finance')) {
        this.isFinanceOpen.set(false);
      }
    });
  }

  toggleFinance(): void {
    this.isFinanceOpen.update((open) => !open);
  }
}
