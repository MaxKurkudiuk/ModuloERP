import { TestBed } from '@angular/core/testing';
import { ToastService } from './toast.service';

describe('ToastService', () => {
  let service: ToastService;

  beforeEach(() => {
    TestBed.configureTestingModule({});
    service = TestBed.inject(ToastService);
  });

  it('should be created', () => {
    expect(service).toBeTruthy();
  });

  it('adds a toast on show and removes it on dismiss', () => {
    service.show('Помилка', 60000);
    expect(service.toasts()).toHaveLength(1);
    expect(service.toasts()[0].message).toBe('Помилка');
    service.dismiss(service.toasts()[0].id);
    expect(service.toasts()).toHaveLength(0);
  });
});
