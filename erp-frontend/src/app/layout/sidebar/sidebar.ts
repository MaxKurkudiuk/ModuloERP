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

  // Discount rules are Admin-only; the API enforces the same rule.
  readonly isAdmin = computed(() => this.auth.currentUser()?.role === 'Admin');

  readonly isFinanceOpen = signal(false);

  constructor() {
    // Keep the Finance submenu open on any finance page; close when leaving.
    this.router.events.subscribe(() => {
      const url = this.router.url;
      this.isFinanceOpen.set(url.startsWith('/finance'));
    });
  }

  toggleFinance(): void {
    this.isFinanceOpen.update((open) => !open);
  }
}
