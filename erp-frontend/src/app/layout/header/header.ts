import { ConnectedPosition, OverlayModule } from '@angular/cdk/overlay';
import { Component, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRouteSnapshot, NavigationEnd, Router } from '@angular/router';
import { filter } from 'rxjs';
import { AuthService } from '../../core/services/auth.service';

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

  // Deepest route `title` (routes define Ukrainian titles); falls back to Dashboard.
  readonly pageTitle = signal('Дашборд');
  readonly isMenuOpen = signal(false);
  readonly MENU_POSITIONS = MENU_POSITIONS;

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
