import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { ToastService } from '../../../core/services/toast.service';

@Component({
  selector: 'app-ui-toasts',
  imports: [],
  templateUrl: './ui-toasts.html',
  styleUrl: './ui-toasts.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class UiToasts {
  protected readonly toasts = inject(ToastService).toasts;
  private readonly toastService = inject(ToastService);

  dismiss(id: number): void {
    this.toastService.dismiss(id);
  }
}
