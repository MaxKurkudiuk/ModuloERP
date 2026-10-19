import { ConnectedPosition, OverlayModule } from '@angular/cdk/overlay';
import { Component, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRouteSnapshot, NavigationEnd, Router } from '@angular/router';
import { filter } from 'rxjs';
import { AuthService } from '../../core/services/auth.service';
import { Theme, ThemeService } from '../../core/services/theme.service';

// Account menu sits under the user block: right-aligned below, falling back
// above. CDK renders it outside the header so it is never clipped.
const MENU_POSITIONS: ConnectedPosition[] = [
  { originX: 'end', originY: 'bottom', overlayX: 'end', overlayY: 'top', offsetY: 4 },
  { originX: 'end', originY: 'top', overlayX: 'end', overlayY: 'bottom', offsetY: -4 },
];

@Component({
  selector: 'app-header',
  imports: [OverlayModule],
  templateUrl: './header.html',
  styleUrl: './header.css',
})
export class Header {
  protected readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly themeService = inject(ThemeService);

  // Deepest route `title` (routes define Ukrainian titles); falls back to Dashboard.
  readonly pageTitle = signal('Дашборд');
  readonly isMenuOpen = signal(false);
  readonly theme = this.themeService.theme;
  readonly MENU_POSITIONS = MENU_POSITIONS;

  // Stage 18.6: names are the identity; legacy accounts fall back to email.
  readonly displayName = computed(() => {
    const user = this.auth.currentUser();
    if (user === null) {
      return 'Користувач';
    }
    const fullName = [user.firstName, user.lastName]
      .filter((part): part is string => typeof part === 'string' && part.trim() !== '')
      .join(' ')
      .trim();
    return fullName || user.email || 'Користувач';
  });

  constructor() {
    this.router.events
      .pipe(
        filter((e): e is NavigationEnd => e instanceof NavigationEnd),
        takeUntilDestroyed(),
      )
      .subscribe(() => {
        this.pageTitle.set(findTitle(this.router.routerState.snapshot.root));
      });
  }

  toggleMenu(): void {
    this.isMenuOpen.update((open) => !open);
  }

  closeMenu(): void {
    this.isMenuOpen.set(false);
  }

  openProfile(): void {
    this.closeMenu();
    void this.router.navigate(['/profile']);
  }

  setTheme(theme: Theme): void {
    this.themeService.setTheme(theme);
  }

  themeOptionClass(theme: Theme): string {
    const base =
      'flex flex-1 items-center justify-center gap-1 rounded-md border px-2 py-1.5 text-xs';
    return this.theme() === theme
      ? `${base} border-blue-500 bg-slate-100 font-medium text-slate-900`
      : `${base} border-slate-300 text-slate-700 hover:bg-slate-100`;
  }

  logout(): void {
    this.closeMenu();
    this.auth.logout();
  }
}

function findTitle(route: ActivatedRouteSnapshot | null): string {
  let title = 'Дашборд';
  let node: ActivatedRouteSnapshot | null = route;
  while (node !== null) {
    if (typeof node.title === 'string' && node.title !== '') {
      title = node.title;
    }
    node = node.firstChild;
  }
  return title;
}
