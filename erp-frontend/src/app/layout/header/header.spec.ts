import { Component, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';

import { AuthService } from '../../core/services/auth.service';
import { Theme, ThemeService } from '../../core/services/theme.service';
import { Header } from './header';

@Component({ selector: 'app-profile-stub', template: '<p>profile</p>' })
class ProfileStub {}

describe('Header', () => {
  let component: Header;
  let fixture: ComponentFixture<Header>;
  let router: Router;
  let loggedOut = false;
  let theme = signal<Theme>('light');
  let currentUser = signal<{
    firstName: string | null;
    lastName: string | null;
    email: string;
    role: string;
  } | null>(null);

  beforeEach(async () => {
    loggedOut = false;
    theme = signal<Theme>('light');
    currentUser = signal({
      firstName: 'Олена',
      lastName: 'Коваль',
      email: 'olena@erp.local',
      role: 'Admin',
    });
    await TestBed.configureTestingModule({
      imports: [Header],
      providers: [
        provideRouter([
          { path: 'profile', component: ProfileStub },
          { path: 'movements', title: 'Історія операцій', component: ProfileStub },
        ]),
        {
          provide: AuthService,
          useValue: {
            currentUser,
            logout: () => {
              loggedOut = true;
            },
          },
        },
        {
          provide: ThemeService,
          useValue: {
            theme,
            setTheme: (value: Theme) => theme.set(value),
          },
        },
      ],
    }).compileComponents();

    router = TestBed.inject(Router);
    fixture = TestBed.createComponent(Header);
    component = fixture.componentInstance;
    fixture.detectChanges();
    await fixture.whenStable();
  });

  afterEach(() => {
    fixture.destroy();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('shows the current full name and role', () => {
    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.textContent).toContain('Олена Коваль');
    expect(compiled.textContent).toContain('Admin');
  });

  it('falls back to the email for legacy accounts without names', () => {
    currentUser.set({
      firstName: null,
      lastName: null,
      email: 'legacy@erp.local',
      role: 'Manager',
    });
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.textContent).toContain('legacy@erp.local');
  });

  it('defaults the breadcrumbs to the dashboard page', () => {
    expect(component.breadcrumbs()).toEqual(['Дашборд']);
    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('#page-title')?.textContent).toContain('Дашборд');
  });

  it('prefixes the breadcrumbs with the section for mapped routes', async () => {
    await router.navigate(['/movements']);
    await fixture.whenStable();

    expect(component.breadcrumbs()).toEqual(['Складський облік', 'Історія операцій']);

    const compiled = fixture.nativeElement as HTMLElement;
    const crumbs = compiled.querySelectorAll('.erp-breadcrumb');
    expect(crumbs).toHaveLength(2);
    expect(crumbs[0].classList.contains('erp-breadcrumb--current')).toBe(false);
    expect(crumbs[1].classList.contains('erp-breadcrumb--current')).toBe(true);
  });

  it('toggles the account menu from the user block', () => {
    const trigger = (fixture.nativeElement as HTMLElement).querySelector(
      'button[aria-haspopup="menu"]',
    ) as HTMLButtonElement;

    trigger.click();
    fixture.detectChanges();
    expect(component.isMenuOpen()).toBe(true);
    expect(trigger.getAttribute('aria-expanded')).toBe('true');

    trigger.click();
    fixture.detectChanges();
    expect(component.isMenuOpen()).toBe(false);
  });

  it('opens the menu with profile and logout entries', async () => {
    await openMenu();

    const items = Array.from(document.querySelectorAll('[role="menuitem"]'));
    const labels = items.map((item) => item.textContent ?? '');

    expect(labels).toHaveLength(2);
    expect(labels[0]).toContain('Мій профіль');
    expect(labels[1]).toContain('Вийти');
  });

  it('switches the theme from the account menu without closing it', async () => {
    await openMenu();

    const options = Array.from(
      document.querySelectorAll('[role="menuitemradio"]'),
    ) as HTMLButtonElement[];

    expect(options.map((option) => option.textContent?.trim())).toEqual([
      '☀️ Світла',
      '🌙 Темна',
    ]);
    expect(options[0].getAttribute('aria-checked')).toBe('true');
    expect(options[1].getAttribute('aria-checked')).toBe('false');

    options[1].click();
    fixture.detectChanges();

    expect(theme()).toBe('dark');
    expect(options[0].getAttribute('aria-checked')).toBe('false');
    expect(options[1].getAttribute('aria-checked')).toBe('true');
    expect(component.isMenuOpen()).toBe(true);
  });

  it('navigates to the profile page and closes the menu', async () => {
    await openMenu();

    menuItem('Мій профіль').click();
    await fixture.whenStable();

    expect(router.url).toBe('/profile');
    expect(component.isMenuOpen()).toBe(false);
  });

  it('logs out from the menu and closes it', async () => {
    await openMenu();

    menuItem('Вийти').click();
    await fixture.whenStable();

    expect(loggedOut).toBe(true);
    expect(component.isMenuOpen()).toBe(false);
  });

  async function openMenu(): Promise<void> {
    const trigger = (fixture.nativeElement as HTMLElement).querySelector(
      'button[aria-haspopup="menu"]',
    ) as HTMLButtonElement;
    trigger.click();
    fixture.detectChanges();
    await fixture.whenStable();
  }

  function menuItem(label: string): HTMLButtonElement {
    const item = Array.from(document.querySelectorAll('[role="menuitem"]')).find((element) =>
      element.textContent?.includes(label),
    );
    if (!item) {
      throw new Error(`Menu item "${label}" not rendered.`);
    }
    return item as HTMLButtonElement;
  }
});
