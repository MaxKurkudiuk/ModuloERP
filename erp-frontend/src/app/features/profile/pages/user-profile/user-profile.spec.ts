import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Observable, of, throwError } from 'rxjs';

import { ToastService } from '../../../../core/services/toast.service';
import { ChangePasswordRequest, Profile } from '../../models/profile.models';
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
  let toasts: ToastService;
  let profileStub: {
    getMe: () => Observable<Profile>;
    changePassword: (request: ChangePasswordRequest) => Observable<void>;
  };

  beforeEach(async () => {
    profileStub = {
      getMe: () => of({ ...PROFILE }),
      changePassword: () => of(undefined),
    };
    await TestBed.configureTestingModule({
      imports: [UserProfile],
      providers: [{ provide: ProfileService, useValue: profileStub }],
    }).compileComponents();

    toasts = TestBed.inject(ToastService);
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

  it('keeps the password button disabled until the form is valid', () => {
    const submit = () =>
      (fixture.nativeElement as HTMLElement).querySelector(
        'button[type="submit"]',
      ) as HTMLButtonElement;

    expect(submit().disabled).toBe(true);

    fillPasswordForm();
    fixture.detectChanges();

    expect(component.passwordForm.valid).toBe(true);
    expect(submit().disabled).toBe(false);
  });

  it('flags a mismatched confirmation', () => {
    fillPasswordForm('Erp_New456!', 'Erp_New456?');

    expect(component.passwordForm.controls.confirmNewPassword.errors).toEqual({
      passwordMismatch: true,
    });
    expect(component.passwordForm.invalid).toBe(true);

    // Fixing the new password re-validates the confirmation against it.
    component.passwordForm.controls.newPassword.setValue('Erp_New456?');
    expect(component.passwordForm.controls.confirmNewPassword.errors).toBeNull();
  });

  it('flags weak new passwords', () => {
    fillPasswordForm('short1!', 'short1!');
    expect(component.passwordForm.controls.newPassword.errors).toHaveProperty('minlength');

    fillPasswordForm('abcdefgh!', 'abcdefgh!');
    expect(component.passwordForm.controls.newPassword.errors).toEqual({ passwordDigit: true });

    fillPasswordForm('abcdefgh1', 'abcdefgh1');
    expect(component.passwordForm.controls.newPassword.errors).toEqual({ passwordSpecial: true });
  });

  it('submits the payload, resets the form, and toasts success', () => {
    let sent: ChangePasswordRequest | null = null;
    profileStub.changePassword = (request) => {
      sent = request;
      return of(undefined);
    };
    component.togglePasswordForm();
    fillPasswordForm();

    component.changePassword();

    expect(sent).toEqual({
      currentPassword: 'Erp_Old123!',
      newPassword: 'Erp_New456!',
      confirmNewPassword: 'Erp_New456!',
    });
    expect(component.passwordForm.getRawValue()).toEqual({
      currentPassword: '',
      newPassword: '',
      confirmNewPassword: '',
    });
    expect(component.isPasswordFormOpen()).toBe(false);
    expect(component.isSavingPassword()).toBe(false);
    expect(toasts.toasts().map((t) => t.message)).toContain('Пароль успішно змінено.');
  });

  it('shows the backend message when the current password is wrong', () => {
    profileStub.changePassword = () =>
      throwError(() => ({
        error: { errors: { CurrentPassword: ['Поточний пароль неправильний.'] } },
      }));
    fillPasswordForm();

    component.changePassword();

    expect(component.passwordError()).toBe('Поточний пароль неправильний.');
    expect(component.isSavingPassword()).toBe(false);
    expect(component.passwordForm.controls.currentPassword.value).toBe('Erp_Old123!');
  });

  it('starts with the password form collapsed', () => {
    expect(component.isPasswordFormOpen()).toBe(false);
    expect(passwordToggle().textContent).toContain('Змінити пароль');
    expect(passwordToggle().getAttribute('aria-expanded')).toBe('false');
    expect(passwordPanel().getAttribute('style')).toContain('grid-template-rows: 0fr');
    expect(passwordPanel().hasAttribute('inert')).toBe(true);
  });

  it('expands and collapses the password form', () => {
    passwordToggle().click();
    fixture.detectChanges();

    expect(component.isPasswordFormOpen()).toBe(true);
    expect(passwordToggle().textContent).toContain('Згорнути');
    expect(passwordToggle().getAttribute('aria-expanded')).toBe('true');
    expect(passwordPanel().getAttribute('style')).toContain('grid-template-rows: 1fr');
    expect(passwordPanel().hasAttribute('inert')).toBe(false);
    expect(passwordPanel().className).toContain('transition-[grid-template-rows]');

    passwordToggle().click();
    fixture.detectChanges();

    expect(component.isPasswordFormOpen()).toBe(false);
    expect(passwordToggle().textContent).toContain('Змінити пароль');
    expect(passwordPanel().getAttribute('style')).toContain('grid-template-rows: 0fr');
  });

  it('keeps the password block narrow with stacked fields and a bottom submit', () => {
    const form = (fixture.nativeElement as HTMLElement).querySelector(
      'form',
    ) as HTMLFormElement;
    const fields = Array.from(form.querySelectorAll('app-ui-input'));
    const submit = form.querySelector('button[type="submit"]') as HTMLButtonElement;

    expect(form.className).toContain('max-w-[400px]');
    expect(form.className).not.toContain('bg-white');
    expect(form.className).not.toContain('border');
    expect(fields).toHaveLength(3);
    expect(fields[0].parentElement).toBe(fields[1].parentElement);
    expect(fields[1].parentElement).toBe(fields[2].parentElement);
    expect(fields[0].parentElement?.className).toContain('space-y-4');
    expect(submit.closest('div')).toBe(form.lastElementChild);
    expect(submit.closest('div')?.className).toContain('[&_button]:w-full');
  });

  it('hides required messages until a field is touched', () => {
    const text = () => (fixture.nativeElement as HTMLElement).textContent ?? '';

    expect(text()).not.toContain("Це поле обов'язкове");

    component.passwordForm.controls.currentPassword.markAsTouched();
    fixture.detectChanges();

    expect(text()).toContain("Це поле обов'язкове");
  });

  function passwordToggle(): HTMLButtonElement {
    return (fixture.nativeElement as HTMLElement).querySelector(
      'button[aria-controls="password-form"]',
    ) as HTMLButtonElement;
  }

  function passwordPanel(): HTMLElement {
    const form = (fixture.nativeElement as HTMLElement).querySelector(
      '#password-form',
    ) as HTMLFormElement;
    return form.closest('.grid') as HTMLElement;
  }

  function fillPasswordForm(newPassword = 'Erp_New456!', confirm = 'Erp_New456!'): void {
    component.passwordForm.setValue({
      currentPassword: 'Erp_Old123!',
      newPassword,
      confirmNewPassword: confirm,
    });
  }
});
