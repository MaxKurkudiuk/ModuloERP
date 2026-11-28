import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { SimpleChange } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';

import {
  CustomerDetails,
  CustomerStatus,
  LoyaltyTier,
} from '../../models/crm.models';
import { CustomerFormModal } from './customer-form-modal';

describe('CustomerFormModal', () => {
  let fixture: ComponentFixture<CustomerFormModal>;
  let component: CustomerFormModal;
  let http: HttpTestingController;

  const details: CustomerDetails = {
    id: 7,
    code: 'CUS-000007',
    name: 'Іван Петренко',
    phone: '+380671234567',
    email: 'ivan@example.com',
    address: 'м. Київ, вул. Хрещатик 1',
    notes: 'Постійний клієнт',
    status: CustomerStatus.Active,
    ordersCount: 4,
    totalSpent: 12000,
    pipelineAmount: 0,
    firstOrderAt: null,
    lastOrderAt: null,
    rfmScore: '345',
    rfmSegment: 'Loyal',
    createdAt: '2026-01-01T00:00:00Z',
    updatedAt: '2026-02-01T00:00:00Z',
    loyalty: {
      pointsBalance: 1250,
      tier: LoyaltyTier.Silver,
      totalEarned: 1250,
      totalRedeemed: 0,
      updatedAt: '2026-02-01T00:00:00Z',
    },
  };

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [CustomerFormModal],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();

    fixture = TestBed.createComponent(CustomerFormModal);
    component = fixture.componentInstance;
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  function open(customer: CustomerDetails | null = null): void {
    component.customer = customer;
    component.isOpen = true;
    component.ngOnChanges({ isOpen: new SimpleChange(false, true, false) });
    fixture.detectChanges();
  }

  it('starts empty in create mode', () => {
    open();

    expect(component.isEdit).toBe(false);
    expect(component.form.getRawValue()).toEqual({
      name: '',
      phone: '',
      email: '',
      address: '',
      notes: '',
    });
  });

  it('prefills the form in edit mode with a masked phone', () => {
    open(details);

    expect(component.isEdit).toBe(true);
    expect(component.form.controls.name.value).toBe('Іван Петренко');
    expect(component.form.controls.phone.value).toBe('+38 (067) 123-45-67');
    expect(component.form.controls.email.value).toBe('ivan@example.com');
  });

  it('blocks an invalid form without calling the API', () => {
    open();
    component.form.controls.name.setValue('   ');
    component.save();

    http.expectNone((r) => r.url.endsWith('crm/customers'));
    expect(component.form.controls.name.touched).toBe(true);
  });

  it('creates a customer and emits the saved card', () => {
    open();
    let saved: CustomerDetails | undefined;
    component.saved.subscribe((value) => (saved = value));

    component.form.setValue({
      name: '  Новий Клієнт ',
      phone: '+38 (067) 123-45-67',
      email: '',
      address: '',
      notes: '',
    });
    component.save();

    const req = http.expectOne((r) => r.url.endsWith('crm/customers') && r.method === 'POST');
    expect(req.request.body).toEqual({
      name: 'Новий Клієнт',
      phone: '+38 (067) 123-45-67',
      email: null,
      address: null,
      notes: null,
    });
    req.flush({ ...details, id: 8 });

    expect(saved?.id).toBe(8);
    expect(component.isSaving()).toBe(false);
  });

  it('updates the edited customer by id', () => {
    open(details);
    component.form.controls.name.setValue('Іван Петренко (оновлено)');
    component.save();

    const req = http.expectOne((r) => r.url.endsWith('crm/customers/7') && r.method === 'PUT');
    expect(req.request.body.name).toBe('Іван Петренко (оновлено)');
    req.flush(details);
  });

  it('explains a duplicate phone/email with a 409 and stays open', () => {
    open();
    component.form.setValue({
      name: 'Дубль',
      phone: '+38 (067) 123-45-67',
      email: '',
      address: '',
      notes: '',
    });
    component.save();

    http
      .expectOne((r) => r.url.endsWith('crm/customers') && r.method === 'POST')
      .flush(
        {
          title: 'Duplicate resource.',
          status: 409,
          detail: 'Клієнт з таким номером телефону вже існує.',
        },
        { status: 409, statusText: 'Conflict' },
      );

    expect(component.saveError()).toContain('вже існує');
    expect(component.isSaving()).toBe(false);
  });

  it('clears the previous edit when reopened in create mode', () => {
    open(details);
    component.form.controls.name.setValue('Змінене імʼя');

    component.isOpen = false;
    component.ngOnChanges({ isOpen: new SimpleChange(true, false, false) });
    open();

    expect(component.form.controls.name.value).toBe('');
  });
});
