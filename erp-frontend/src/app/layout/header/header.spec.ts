import { Component } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';

import { AuthService } from '../../core/services/auth.service';
import { Header } from './header';

@Component({ selector: 'app-profile-stub', template: '<p>profile</p>' })
class ProfileStub {}

describe('Header', () => {
  let component: Header;
  let fixture: ComponentFixture<Header>;
  let router: Router;
  let loggedOut = false;

  beforeEach(async () => {
    loggedOut = false;
    await TestBed.configureTestingModule({
      imports: [Header],
      providers: [
        provideRouter([{ path: 'profile', component: ProfileStub }]),
        {
          provide: AuthService,
          useValue: {
            currentUser: () => ({ username: 'admin', role: 'Admin' }),
            logout: () => {
              loggedOut = true;
            },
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

  it('shows the current username and role', () => {
    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.textContent).toContain('admin');
    expect(compiled.textContent).toContain('Admin');
  });

  it('defaults the page title to Dashboard', () => {
    expect(component.pageTitle()).toBe('Дашборд');
    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('h1')?.textContent).toBe('Дашборд');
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
