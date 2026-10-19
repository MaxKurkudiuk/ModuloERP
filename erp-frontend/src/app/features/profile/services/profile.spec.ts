import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { ProfileService } from './profile';

describe('ProfileService', () => {
  let service: ProfileService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(ProfileService);
    http = TestBed.inject(HttpTestingController);
  });

  it('should be created', () => {
    expect(service).toBeTruthy();
  });

  it('fetches the current user profile', () => {
    service.getMe().subscribe((profile) => {
      expect(profile.username).toBe('manager');
      expect(profile.role).toBe(1);
    });

    const req = http.expectOne((r) => r.url.endsWith('profile/me'));
    expect(req.request.method).toBe('GET');
    req.flush({
      email: 'manager@erp.local',
      username: 'manager',
      firstName: 'Олена',
      lastName: 'Коваль',
      role: 1,
      createdAt: '2026-10-19T12:00:00Z',
    });
    http.verify();
  });

  it('puts the editable profile fields', () => {
    const request = {
      username: 'iryna',
      firstName: 'Ірина',
      lastName: null,
      email: 'iryna@erp.local',
    };

    service.updateInfo(request).subscribe((profile) => {
      expect(profile.email).toBe('iryna@erp.local');
      expect(profile.firstName).toBe('Ірина');
    });

    const req = http.expectOne((r) => r.url.endsWith('profile/update-info'));
    expect(req.request.method).toBe('PUT');
    expect(req.request.body).toEqual(request);
    req.flush({
      email: 'iryna@erp.local',
      username: 'manager',
      firstName: 'Ірина',
      lastName: null,
      role: 1,
      createdAt: '2026-10-19T12:00:00Z',
    });
    http.verify();
  });

  it('posts the password change payload', () => {
    const request = {
      currentPassword: 'Erp_Old123!',
      newPassword: 'Erp_New456!',
      confirmNewPassword: 'Erp_New456!',
    };

    service.changePassword(request).subscribe();

    const req = http.expectOne((r) => r.url.endsWith('profile/change-password'));
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual(request);
    req.flush(null);
    http.verify();
  });
});
