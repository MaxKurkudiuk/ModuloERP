import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { Profile } from '../../models/profile.models';
import { ProfileService } from '../../services/profile';

// Ukrainian role labels — same wording as the registration form.
const ROLE_LABELS: Record<number, string> = {
  0: 'Адмін',
  1: 'Менеджер',
  2: 'Працівник складу',
};

// Role badge palette, mirroring the order-status badges (blue for Manager).
const ROLE_BADGE_CLASSES: Record<number, string> = {
  0: 'bg-purple-100 text-purple-800',
  1: 'bg-blue-100 text-blue-800',
  2: 'bg-slate-200 text-slate-700',
};

@Component({
  selector: 'app-user-profile',
  imports: [],
  templateUrl: './user-profile.html',
  styleUrl: './user-profile.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class UserProfile implements OnInit {
  private readonly profileService = inject(ProfileService);

  readonly profile = signal<Profile | null>(null);
  readonly isLoading = signal(true);
  readonly loadError = signal<string | null>(null);

  ngOnInit(): void {
    this.loadProfile();
  }

  loadProfile(): void {
    this.isLoading.set(true);
    this.loadError.set(null);
    this.profileService.getMe().subscribe({
      next: (profile) => {
        this.profile.set(profile);
        this.isLoading.set(false);
      },
      error: () => {
        this.profile.set(null);
        this.loadError.set('Не вдалося завантажити профіль.');
        this.isLoading.set(false);
      },
    });
  }

  roleLabel(role: number): string {
    return ROLE_LABELS[role] ?? '—';
  }

  roleBadgeClass(role: number): string {
    return ROLE_BADGE_CLASSES[role] ?? 'bg-slate-100 text-slate-600';
  }

  // Names are optional (accounts from before Stage 17) — show a dash instead
  // of blank space.
  displayName(value: string | null): string {
    return value !== null && value.trim() !== '' ? value : '—';
  }
}
