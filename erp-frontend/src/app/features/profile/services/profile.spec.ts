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
});
