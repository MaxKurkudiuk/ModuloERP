import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { ApiService } from '../../../core/services/api.service';
import { ChangePasswordRequest, Profile } from '../models/profile.models';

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
}
