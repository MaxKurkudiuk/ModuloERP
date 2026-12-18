import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router } from '@angular/router';
import { Observable, of, ReplaySubject, throwError } from 'rxjs';

import { ToastService } from '../../../../core/services/toast.service';
import {
  DeliveryProviderCode,
  ShipmentDetails,
  ShipmentStatus,
} from '../../models/delivery.models';
import { DeliveryService } from '../../services/delivery';
import { ShipmentDetailsPage } from './shipment-details';

const SHIPMENT: ShipmentDetails = {
  id: 3,
  orderId: 7,
  providerId: 1,
  providerName: 'Нова пошта',
  providerCode: DeliveryProviderCode.NovaPoshta,
  trackingNumber: 'NP-000000001',
  providerShipmentId: 'np-abc',
  status: ShipmentStatus.InTransit,
  cost: 150,
  currency: 'UAH',
  createdAt: '2026-12-15T10:00:00Z',
  updatedAt: '2026-12-16T12:00:00Z',
  lastSyncedAt: '2026-12-16T12:00:00Z',
  tracking: [
    {
      id: 2,
      status: ShipmentStatus.InTransit,
      statusDescription: 'Прибуло до міста',
      city: 'Київ',
      warehouse: 'Відділення 5',
      occurredAt: '2026-12-16T12:00:00Z',
    },
    {
      id: 1,
      status: ShipmentStatus.Created,
      statusDescription: 'ТТН створено',
      city: null,
      warehouse: null,
      occurredAt: '2026-12-15T10:00:00Z',
    },
  ],
};

describe('ShipmentDetailsPage', () => {
  let component: ShipmentDetailsPage;
  let fixture: ComponentFixture<ShipmentDetailsPage>;
  let getShipmentCalls: number[] = [];
  let syncCalls: number[] = [];
  let syncResult: Observable<ShipmentDetails> | null = null;
  let loadResult: Observable<ShipmentDetails> | null = null;
  let paramId: string | null = '3';
  let navigatedRoutes: unknown[][] = [];

  let deliveryStub: {
    getShipment: (id: number) => Observable<ShipmentDetails>;
    syncTracking: (id: number) => Observable<ShipmentDetails>;
  };
  let routeStub: {
    snapshot: { paramMap: { get: (key: string) => string | null } };
  };
  let routerStub: { navigate: (commands: unknown[]) => Promise<boolean> };

  function buildProviders(): unknown[] {
    return [
      { provide: DeliveryService, useValue: deliveryStub },
      { provide: ActivatedRoute, useValue: routeStub },
      { provide: Router, useValue: routerStub },
    ];
  }

  // The real root ToastService is used (UiToasts reads its signal); tests
  // assert on the signal contents instead of stubbing show().
  function toastTexts(): string[] {
    return TestBed.inject(ToastService)
      .toasts()
      .map((t) => t.message);
  }

  beforeEach(async () => {
    getShipmentCalls = [];
    syncCalls = [];
    syncResult = null;
    loadResult = null;
    paramId = '3';
    navigatedRoutes = [];

    deliveryStub = {
      getShipment: (id) => {
        getShipmentCalls.push(id);
        return loadResult ?? of(SHIPMENT);
      },
      syncTracking: (id) => {
        syncCalls.push(id);
        return syncResult ?? of(SHIPMENT);
      },
    };
    routeStub = {
      snapshot: {
        paramMap: {
          get: (key) => (key === 'id' ? paramId : null),
        },
      },
    };
    routerStub = {
      navigate: (commands) => {
        navigatedRoutes.push(commands);
        return Promise.resolve(true);
      },
    };

    await TestBed.configureTestingModule({
      imports: [ShipmentDetailsPage],
      providers: buildProviders(),
    }).compileComponents();

    fixture = TestBed.createComponent(ShipmentDetailsPage);
    component = fixture.componentInstance;
    fixture.detectChanges();
    await fixture.whenStable();
  });

  it('loads the shipment from the route id on init', () => {
    expect(getShipmentCalls).toEqual([3]);
    expect(component.shipment()?.trackingNumber).toBe('NP-000000001');
    expect(component.isLoading()).toBe(false);
  });

  it('renders the carrier status history, newest first', () => {
    const rows = fixture.nativeElement.querySelectorAll(
      '#table-shipment-tracking tbody tr',
    );
    expect(rows).toHaveLength(2);
    expect(rows[0].textContent).toContain('Прибуло до міста');
    expect(rows[1].textContent).toContain('ТТН створено');
  });

  it('replaces the row and toasts after a successful sync', () => {
    const delivered: ShipmentDetails = {
      ...SHIPMENT,
      status: ShipmentStatus.Delivered,
      tracking: [
        {
          id: 3,
          status: ShipmentStatus.Delivered,
          statusDescription: 'Доставлено',
          city: 'Київ',
          warehouse: null,
          occurredAt: '2026-12-17T09:00:00Z',
        },
        ...SHIPMENT.tracking,
      ],
    };
    syncResult = of(delivered);

    component.sync();

    expect(syncCalls).toEqual([3]);
    expect(component.shipment()?.status).toBe(ShipmentStatus.Delivered);
    expect(toastTexts().join(' ')).toContain('синхронізовано');
  });

  it('toasts the backend message when the carrier refuses a sync', () => {
    syncResult = throwError(() => ({
      status: 502,
      error: { detail: 'Перевізник недоступний.' },
    }));

    component.sync();

    expect(toastTexts().join(' ')).toContain('Перевізник недоступний.');
    // The current row stays visible after a failed sync.
    expect(component.shipment()?.status).toBe(ShipmentStatus.InTransit);
  });

  it('shows an error banner when the load fails', () => {
    loadResult = throwError(() => ({ status: 404 }));

    component.load();

    expect(component.loadError()).toBe('Не вдалося завантажити ТТН.');
  });

  it('navigates back to the shipment list', () => {
    component.goBack();

    expect(navigatedRoutes).toEqual([['/delivery']]);
  });

  it('ignores a second sync while one is in flight', () => {
    const pending = new ReplaySubject<ShipmentDetails>(1);
    syncResult = pending.asObservable();

    component.sync();
    expect(component.isSyncing()).toBe(true);

    component.sync();
    expect(syncCalls).toHaveLength(1);

    pending.next({ ...SHIPMENT, status: ShipmentStatus.Delivered });
    // HTTP responses complete after the value; finalize needs the completion
    // to release the in-flight flag.
    pending.complete();
    expect(component.isSyncing()).toBe(false);
    expect(component.shipment()?.status).toBe(ShipmentStatus.Delivered);
  });

  it('shows an error banner for a malformed route id', async () => {
    paramId = 'abc';
    // The beforeEach fixture already loaded id=3; start the capture fresh.
    getShipmentCalls = [];
    TestBed.resetTestingModule();
    await TestBed.configureTestingModule({
      imports: [ShipmentDetailsPage],
      providers: buildProviders(),
    }).compileComponents();

    const fresh = TestBed.createComponent(ShipmentDetailsPage);
    fresh.detectChanges();
    await fresh.whenStable();

    expect(fresh.componentInstance.loadError()).toBe(
      'Некоректний ідентифікатор ТТН.',
    );
    expect(getShipmentCalls).toHaveLength(0);
  });

  it('shows the load error when the shipment id does not exist', async () => {
    paramId = '99';
    loadResult = throwError(() => ({ status: 404 }));
    getShipmentCalls = [];
    TestBed.resetTestingModule();
    await TestBed.configureTestingModule({
      imports: [ShipmentDetailsPage],
      providers: buildProviders(),
    }).compileComponents();

    const fresh = TestBed.createComponent(ShipmentDetailsPage);
    fresh.detectChanges();
    await fresh.whenStable();

    expect(getShipmentCalls).toEqual([99]);
    expect(fresh.componentInstance.loadError()).toBe(
      'Не вдалося завантажити ТТН.',
    );
    // Without a loaded shipment the sync action stays hidden.
    expect(fresh.nativeElement.querySelector('#btn-sync-shipment')).toBeNull();
  });
});
