import { TestBed } from '@angular/core/testing';
import { ToastService } from '../services/toast.service';
import { GlobalErrorHandler } from './global-error.handler';

describe('GlobalErrorHandler', () => {
  let handler: GlobalErrorHandler;
  let toasts: ToastService;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [GlobalErrorHandler],
    });
    handler = TestBed.inject(GlobalErrorHandler);
    toasts = TestBed.inject(ToastService);
  });

  it('should be created', () => {
    expect(handler).toBeTruthy();
  });

  it('shows the backend detail text for problem+json errors', () => {
    handler.handleError({ status: 409, error: { detail: 'Недостатньо товару.' } });
    expect(toasts.toasts().map((t) => t.message)).toEqual(['Недостатньо товару.']);
  });

  it('falls back to a status message when there is no detail', () => {
    handler.handleError({ status: 404 });
    expect(toasts.toasts().map((t) => t.message)).toEqual(['Ресурс не знайдено.']);
  });

  it('reports lost connection for status 0', () => {
    handler.handleError({ status: 0 });
    expect(toasts.toasts()[0].message).toContain("з'єднання");
  });

  it('reports a generic message for non-HTTP errors', () => {
    handler.handleError(new Error('boom'));
    expect(toasts.toasts().map((t) => t.message)).toEqual(['Сталася неочікувана помилка.']);
  });
});
