import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { ApiService } from '../../../core/services/api.service';
import { ChangePasswordRequest, Profile, UpdateProfileRequest } from '../models/profile.models';

@Injectable({
  providedIn: 'root',
})
export class ProfileService {
  private readonly api = inject(ApiService);

  getMe(): Observable<Profile> {
    return this.api.get<Profile>('profile/me');
  }

  changePassword(request: ChangePasswordRequest): Observable<void> {
    return this.api.post<void>('profile/change-password', request);
  }

  updateInfo(request: UpdateProfileRequest): Observable<Profile> {
    return this.api.put<Profile>('profile/update-info', request);
  }
}
