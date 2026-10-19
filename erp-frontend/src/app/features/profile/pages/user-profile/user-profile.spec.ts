import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Observable, of, throwError } from 'rxjs';

import { Profile } from '../../models/profile.models';
import { ProfileService } from '../../services/profile';
import { UserProfile } from './user-profile';

const PROFILE: Profile = {
  email: 'manager@erp.local',
  username: 'manager',
  firstName: 'Олена',
  lastName: 'Коваль',
  role: 1,
  createdAt: '2026-10-19T12:00:00Z',
};

describe('UserProfile', () => {
  let component: UserProfile;
  let fixture: ComponentFixture<UserProfile>;
  let profileStub: { getMe: () => Observable<Profile> };

  beforeEach(async () => {
    profileStub = { getMe: () => of({ ...PROFILE }) };
    await TestBed.configureTestingModule({
      imports: [UserProfile],
      providers: [{ provide: ProfileService, useValue: profileStub }],
    }).compileComponents();

    fixture = TestBed.createComponent(UserProfile);
    component = fixture.componentInstance;
    await fixture.whenStable();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('loads and renders the personal data on init', () => {
    const text = (fixture.nativeElement as HTMLElement).textContent ?? '';

    expect(component.profile()).toEqual(PROFILE);
    expect(component.isLoading()).toBe(false);
    expect(text).toContain('Олена');
    expect(text).toContain('Коваль');
    expect(text).toContain('Менеджер');
    expect(text).toContain('manager@erp.local');
  });

  it('renders the role as a badge', () => {
    const badge = (fixture.nativeElement as HTMLElement).querySelector('dd span');

    expect(badge?.textContent?.trim()).toBe('Менеджер');
    expect(badge?.className).toContain('bg-blue-100');
    expect(badge?.className).toContain('rounded-full');
  });

  it('maps every role to a Ukrainian label and badge', () => {
    expect(component.roleLabel(0)).toBe('Адмін');
    expect(component.roleBadgeClass(0)).toContain('bg-purple-100');
    expect(component.roleLabel(2)).toBe('Працівник складу');
    expect(component.roleBadgeClass(2)).toContain('bg-slate-200');
    expect(component.roleLabel(99)).toBe('—');
    expect(component.roleBadgeClass(99)).toContain('bg-slate-100');
  });

  it('shows a dash for accounts without a stored name', () => {
    component.profile.set({ ...PROFILE, firstName: null, lastName: '  ' });
    fixture.detectChanges();

    const text = (fixture.nativeElement as HTMLElement).textContent ?? '';
    expect(text).toContain('—');
    expect(component.displayName(null)).toBe('—');
    expect(component.displayName('  ')).toBe('—');
    expect(component.displayName('Іван')).toBe('Іван');
  });

  it('shows an inline error when the profile is unreachable', () => {
    profileStub.getMe = () => throwError(() => new Error('offline'));

    component.loadProfile();

    expect(component.profile()).toBeNull();
    expect(component.loadError()).toBe('Не вдалося завантажити профіль.');
    expect(component.isLoading()).toBe(false);
  });
});
