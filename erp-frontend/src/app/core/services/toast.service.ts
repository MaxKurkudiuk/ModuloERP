import { Injectable, signal } from '@angular/core';

export interface Toast {
  id: number;
  message: string;
}

let nextId = 1;

/** Global toast queue (Stage 12.5). Rendered by UiToasts inside AppLayout. */
@Injectable({
  providedIn: 'root',
})
export class ToastService {
  readonly toasts = signal<Toast[]>([]);

  show(message: string, durationMs = 5000): void {
    const id = nextId++;
    this.toasts.update((list) => [...list, { id, message }]);
    setTimeout(() => this.dismiss(id), durationMs);
  }

  dismiss(id: number): void {
    this.toasts.update((list) => list.filter((t) => t.id !== id));
  }
}
