import {
  ChangeDetectionStrategy,
  Component,
  OnInit,
  inject,
  signal,
} from '@angular/core';
import { DatePipe } from '@angular/common';
import { ActivatedRoute, Router } from '@angular/router';
import { finalize } from 'rxjs';
import { UiButton } from '../../../../shared/components/ui-button/ui-button';
import { UiToasts } from '../../../../shared/components/ui-toasts/ui-toasts';
import { ToastService } from '../../../../core/services/toast.service';
import { readErrorMessage } from '../../../../core/utils/http-error';
import { formatMoney } from '../../../../shared/utils/format';
import {
  SHIPMENT_STATUS_BADGE_CLASSES,
  SHIPMENT_STATUS_LABELS,
  ShipmentDetails,
  ShipmentStatus,
} from '../../models/delivery.models';
import { DeliveryService } from '../../services/delivery';

// GET /api/delivery/shipments/{id}: the shipment card plus its carrier status
// history (newest first). The sync button polls one carrier report; when the
// carrier answers Delivered the backend ships the order automatically.
@Component({
  selector: 'app-shipment-details',
  imports: [DatePipe, UiButton, UiToasts],
  templateUrl: './shipment-details.html',
  styleUrl: './shipment-details.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ShipmentDetailsPage implements OnInit {
  private readonly delivery = inject(DeliveryService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly toasts = inject(ToastService);

  readonly shipment = signal<ShipmentDetails | null>(null);
  readonly isLoading = signal(true);
  readonly loadError = signal<string | null>(null);
  readonly isSyncing = signal(false);

  private shipmentId = 0;

  ngOnInit(): void {
    const id = Number(this.route.snapshot.paramMap.get('id'));
    if (!Number.isInteger(id) || id <= 0) {
      this.loadError.set('Некоректний ідентифікатор ТТН.');
      this.isLoading.set(false);
      return;
    }
    this.shipmentId = id;
    this.load();
  }

  load(): void {
    this.isLoading.set(true);
    this.loadError.set(null);
    this.delivery.getShipment(this.shipmentId).subscribe({
      next: (shipment) => {
        this.shipment.set(shipment);
        this.isLoading.set(false);
      },
      error: () => {
        this.loadError.set('Не вдалося завантажити ТТН.');
        this.isLoading.set(false);
      },
    });
  }

  sync(): void {
    if (this.isSyncing()) {
      return;
    }
    this.isSyncing.set(true);
    this.delivery
      .syncTracking(this.shipmentId)
      .pipe(finalize(() => this.isSyncing.set(false)))
      .subscribe({
        next: (shipment) => {
          // The refreshed row carries the new status and tracking history.
          this.shipment.set(shipment);
          this.toasts.show('Статус ТТН синхронізовано.');
        },
        // Carrier failures arrive as 502 with the provider message.
        error: (err: unknown) => {
          this.toasts.show(
            readErrorMessage(err, 'Не вдалося синхронізувати статус.'),
          );
        },
      });
  }

  goBack(): void {
    this.router.navigate(['/delivery']);
  }

  statusLabel(status: ShipmentStatus): string {
    return SHIPMENT_STATUS_LABELS[status] ?? String(status);
  }

  statusBadgeClass(status: ShipmentStatus): string {
    return SHIPMENT_STATUS_BADGE_CLASSES[status] ?? 'erp-badge--neutral';
  }

  money(value: number | string): string {
    return formatMoney(value);
  }
}
