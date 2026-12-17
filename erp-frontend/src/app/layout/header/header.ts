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

  // Breadcrumb trail for the header: conceptual section + current page label.
  // Falls back to the page title alone (Dashboard) before the first navigation.
  readonly breadcrumbs = signal<string[]>(['Дашборд']);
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
        this.breadcrumbs.set(
          findBreadcrumbs(this.router.routerState.snapshot.root, this.router.url),
        );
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
    return this.theme() === theme
      ? 'erp-theme-option erp-theme-option--active'
      : 'erp-theme-option';
  }

  logout(): void {
    this.closeMenu();
    this.auth.logout();
  }
}

// Conceptual nav sections for the breadcrumb trail; mirrors the sidebar's
// top-level areas. The sidebar is a flat link list (no titled parent routes),
// so the grouping lives here: /movements counts as Складський облік because
// stock movements belong to that area. Dashboard and profile have no section.
const BREADCRUMB_SECTIONS: ReadonlyArray<{ prefix: string; label: string }> = [
  { prefix: '/inventory', label: 'Складський облік' },
  { prefix: '/movements', label: 'Складський облік' },
  { prefix: '/sales', label: 'Продажі' },
  { prefix: '/crm', label: 'Клієнти' },
  { prefix: '/catalog', label: 'Товари' },
  { prefix: '/purchasing', label: 'Закупівлі' },
  { prefix: '/finance', label: 'Фінанси' },
  { prefix: '/admin', label: 'Адміністрування' },
];

function findBreadcrumbs(route: ActivatedRouteSnapshot | null, url: string): string[] {
  // Deepest titled route node is the current page label; falls back to Dashboard.
  let page = 'Дашборд';
  let node: ActivatedRouteSnapshot | null = route;
  while (node !== null) {
    if (typeof node.title === 'string' && node.title !== '') {
      page = node.title;
    }
    node = node.firstChild;
  }
  const section = BREADCRUMB_SECTIONS.find((s) => url.startsWith(s.prefix))?.label;
  return section === undefined ? [page] : [section, page];
}
