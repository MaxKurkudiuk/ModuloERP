import { ErrorHandler, Injectable, NgZone, inject } from '@angular/core';
import { ToastService } from '../services/toast.service';

/**
 * Global error handler (Stage 12.5). Catches anything components did not
 * handle locally (their inline saveError/loadError paths stay as-is) and
 * surfaces it as a toast instead of a silent console error.
 */
@Injectable()
export class GlobalErrorHandler implements ErrorHandler {
  private readonly toasts = inject(ToastService);
  private readonly zone = inject(NgZone);

  handleError(error: unknown): void {
    console.error(error);
    this.zone.run(() => this.toasts.show(toUserMessage(error)));
  }
}

function toUserMessage(error: unknown): string {
  const status =
    typeof error === 'object' && error !== null && 'status' in error
      ? (error as { status: unknown }).status
      : null;

  if (status === 0) {
    return "Немає з'єднання з сервером. Перевірте, що бекенд запущено.";
  }
  if (typeof status === 'number') {
    // Our API returns problem+json {title, status, detail} — prefer its detail text.
    const detail =
      typeof error === 'object' && error !== null && 'error' in error
        ? (error as { error: unknown }).error
        : null;
    const backendDetail =
      typeof detail === 'object' && detail !== null && 'detail' in detail
        ? (detail as { detail: unknown }).detail
        : null;
    if (typeof backendDetail === 'string' && backendDetail.trim() !== '') {
      return backendDetail;
    }
    switch (status) {
      case 400:
        return 'Некоректний запит.';
      case 401:
        return 'Сесія завершилась. Увійдіть знову.';
      case 403:
        return 'Недостатньо прав для цієї дії.';
      case 404:
        return 'Ресурс не знайдено.';
      case 409:
        return 'Недостатньо товару на складі.';
      default:
        return 'Сталася помилка сервера. Спробуйте пізніше.';
    }
  }
  return 'Сталася неочікувана помилка.';
}
