import { WritableSignal, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';

import { AuthUser } from '../../core/models/auth.models';
import { AuthService } from '../../core/services/auth.service';
import { Sidebar } from './sidebar';

describe('Sidebar', () => {
  let fixture: ComponentFixture<Sidebar>;
  let currentUser: WritableSignal<AuthUser | null>;

  beforeEach(async () => {
    currentUser = signal<AuthUser | null>(null);

    await TestBed.configureTestingModule({
      imports: [Sidebar],
      providers: [
        provideRouter([]),
        { provide: AuthService, useValue: { currentUser } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(Sidebar);
    fixture.detectChanges();
    await fixture.whenStable();
  });

  function setRole(role: string | null): void {
    currentUser.set(
      role === null
        ? null
        : {
            token: 'test-token',
            firstName: null,
            lastName: null,
            email: 'user@example.com',
            role,
          },
    );
    fixture.detectChanges();
  }

  it('should create', () => {
    expect(fixture.componentInstance).toBeTruthy();
  });

  it('shows the admin links only for an administrator', () => {
    expect(fixture.nativeElement.querySelector('#nav-admin-users')).toBeNull();
    expect(fixture.nativeElement.querySelector('#nav-admin-outbox')).toBeNull();
    expect(fixture.nativeElement.querySelector('#nav-admin-messaging')).toBeNull();

    setRole('Admin');
    expect(fixture.nativeElement.querySelector('#nav-admin-users')).not.toBeNull();
    expect(fixture.nativeElement.querySelector('#nav-admin-outbox')).not.toBeNull();
    expect(fixture.nativeElement.querySelector('#nav-admin-messaging')).not.toBeNull();

    setRole('Manager');
    expect(fixture.nativeElement.querySelector('#nav-admin-users')).toBeNull();
    expect(fixture.nativeElement.querySelector('#nav-admin-outbox')).toBeNull();
    expect(fixture.nativeElement.querySelector('#nav-admin-messaging')).toBeNull();

    setRole('WarehouseWorker');
    expect(fixture.nativeElement.querySelector('#nav-admin-users')).toBeNull();
    expect(fixture.nativeElement.querySelector('#nav-admin-outbox')).toBeNull();
    expect(fixture.nativeElement.querySelector('#nav-admin-messaging')).toBeNull();
  });
});
