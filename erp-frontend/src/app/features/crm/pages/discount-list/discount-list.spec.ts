import { WritableSignal, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Observable, of, throwError } from 'rxjs';

import { AuthService } from '../../../../core/services/auth.service';
import { AuthUser } from '../../../../core/models/auth.models';
import {
  DiscountRule,
  DiscountType,
  LoyaltyTier,
  SaveDiscountRuleRequest,
} from '../../models/crm.models';
import { CrmService } from '../../services/crm';
import { DiscountList } from './discount-list';

const PERCENT_RULE: DiscountRule = {
  id: 1,
  name: 'Осіння акція',
  type: DiscountType.Percent,
  value: 5,
  appliesToTier: LoyaltyTier.Silver,
  appliesToSegment: null,
  minOrderAmount: 1000,
  validFrom: '2026-11-01T12:00:00Z',
  validTo: '2026-12-01T12:00:00Z',
  priority: 10,
  isActive: true,
  createdAt: '2026-10-01T00:00:00Z',
  updatedAt: '2026-10-01T00:00:00Z',
};

const FIXED_RULE: DiscountRule = {
  id: 2,
  name: 'Фіксована знижка',
  type: DiscountType.Fixed,
  value: 200,
  appliesToTier: null,
  appliesToSegment: 'Loyal',
  minOrderAmount: null,
  validFrom: null,
  validTo: null,
  priority: 0,
  isActive: false,
  createdAt: '2026-10-01T00:00:00Z',
  updatedAt: '2026-10-02T00:00:00Z',
};

function localDateInput(iso: string): string {
  const date = new Date(iso);
  const pad = (part: number) => String(part).padStart(2, '0');
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;
}

describe('DiscountList', () => {
  let component: DiscountList;
  let fixture: ComponentFixture<DiscountList>;
  let currentUser: WritableSignal<AuthUser | null>;

  let rules: DiscountRule[] = [];
  let loadFailure: Error | null = null;
  let lastCreate: SaveDiscountRuleRequest | null = null;
  let lastUpdate: { id: number; body: SaveDiscountRuleRequest } | null = null;
  let deletedId: number | null = null;

  let stub: {
    getDiscountRules: () => Observable<DiscountRule[]>;
    createDiscountRule: (request: SaveDiscountRuleRequest) => Observable<DiscountRule>;
    updateDiscountRule: (
      id: number,
      request: SaveDiscountRuleRequest,
    ) => Observable<DiscountRule>;
    deactivateDiscountRule: (id: number) => Observable<void>;
  };

  beforeEach(async () => {
    rules = [PERCENT_RULE, FIXED_RULE];
    loadFailure = null;
    lastCreate = null;
    lastUpdate = null;
    deletedId = null;

    stub = {
      getDiscountRules: () =>
        loadFailure ? throwError(() => loadFailure) : of(rules),
      createDiscountRule: (request) => {
        lastCreate = request;
        return of({ ...PERCENT_RULE, ...request, id: 99 });
      },
      updateDiscountRule: (id, request) => {
        lastUpdate = { id, body: request };
        return of({ ...PERCENT_RULE, ...request, id });
      },
      deactivateDiscountRule: (id) => {
        deletedId = id;
        return of(undefined);
      },
    };

    currentUser = signal<AuthUser | null>({
      token: 'test-token',
      firstName: null,
      lastName: null,
      email: 'admin@example.com',
      role: 'Admin',
    });

    await TestBed.configureTestingModule({
      imports: [DiscountList],
      providers: [
        { provide: CrmService, useValue: stub },
        { provide: AuthService, useValue: { currentUser } },
        provideRouter([]),
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(DiscountList);
    component = fixture.componentInstance;
    fixture.detectChanges();
    await fixture.whenStable();
  });

  function normalize(text: string): string {
    return text.replace(/\u00a0/g, ' ');
  }

  function setRole(role: string): void {
    currentUser.set({
      token: 'test-token',
      firstName: null,
      lastName: null,
      email: 'user@example.com',
      role,
    });
    fixture.detectChanges();
  }

  it('loads and renders every rule with Ukrainian labels', () => {
    expect(component.rows()).toHaveLength(2);

    const table = fixture.nativeElement.querySelector(
      '#table-discount-rules',
    ) as HTMLElement;
    const text = normalize(table.textContent ?? '');
    expect(text).toContain('Осіння акція');
    expect(text).toContain('5%');
    expect(text).toContain('Срібло');
    expect(text).toContain('1 000 ₴');
    expect(text).toContain('Діє');
    expect(text).toContain('Фіксована знижка');
    expect(text).toContain('200 ₴');
    expect(text).toContain('Лояльний');
    expect(text).toContain('Без обмежень');
    expect(text).toContain('Вимкнено');
  });

  it('shows the empty state when there are no rules', () => {
    rules = [];
    component.load();
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('#empty-discount-rules')).not.toBeNull();
  });

  it('surfaces a load error', () => {
    loadFailure = new Error('boom');
    component.load();
    fixture.detectChanges();

    expect(
      (fixture.nativeElement.querySelector('#error-discount-rules') as HTMLElement)
        .textContent,
    ).toContain('Не вдалося завантажити правила знижок');
  });

  it('renders read-only for a manager', () => {
    setRole('Manager');

    expect(fixture.nativeElement.querySelector('#btn-add-discount-rule')).toBeNull();
    expect(
      fixture.nativeElement.querySelector('#btn-discount-rule-edit-1'),
    ).toBeNull();
    expect(
      fixture.nativeElement.querySelector('#warning-discount-rules-readonly'),
    ).not.toBeNull();
  });

  it('creates a rule with ISO day bounds', () => {
    component.openCreate();
    component.form.setValue({
      name: '  Весняна акція ',
      type: DiscountType.Percent,
      value: 7,
      appliesToTier: LoyaltyTier.Gold,
      appliesToSegment: 'Champions',
      minOrderAmount: 500,
      validFrom: '2026-12-01',
      validTo: '2026-12-31',
      priority: 5,
      isActive: true,
    });
    component.save();

    expect(lastCreate).toEqual({
      name: 'Весняна акція',
      type: DiscountType.Percent,
      value: 7,
      appliesToTier: LoyaltyTier.Gold,
      appliesToSegment: 'Champions',
      minOrderAmount: 500,
      validFrom: new Date('2026-12-01T00:00:00').toISOString(),
      validTo: new Date('2026-12-31T23:59:59.999').toISOString(),
      priority: 5,
      isActive: true,
    });
    expect(component.showModal()).toBe(false);
  });

  it('prefills the form from the row when editing', () => {
    component.openEdit(PERCENT_RULE);

    expect(component.editingId()).toBe(1);
    expect(component.form.controls.name.value).toBe('Осіння акція');
    expect(component.form.controls.type.value).toBe(DiscountType.Percent);
    expect(component.form.controls.value.value).toBe(5);
    expect(component.form.controls.appliesToTier.value).toBe(LoyaltyTier.Silver);
    expect(component.form.controls.validFrom.value).toBe(
      localDateInput('2026-11-01T12:00:00Z'),
    );
    expect(component.form.controls.validTo.value).toBe(
      localDateInput('2026-12-01T12:00:00Z'),
    );
  });

  it('updates the edited rule by id', () => {
    component.openEdit(PERCENT_RULE);
    component.form.controls.name.setValue('Осіння акція 2');
    component.save();

    expect(lastUpdate?.id).toBe(1);
    expect(lastUpdate?.body.name).toBe('Осіння акція 2');
  });

  it('blocks a percent discount above 100 without calling the API', () => {
    component.openCreate();
    component.form.setValue({
      name: 'Завелика',
      type: DiscountType.Percent,
      value: 150,
      appliesToTier: null,
      appliesToSegment: null,
      minOrderAmount: null,
      validFrom: '',
      validTo: '',
      priority: 0,
      isActive: true,
    });
    component.save();

    expect(lastCreate).toBeNull();
    expect(component.hasPercentError).toBe(true);
  });

  it('allows a fixed amount above 100', () => {
    component.openCreate();
    component.form.setValue({
      name: 'Фіксована',
      type: DiscountType.Fixed,
      value: 500,
      appliesToTier: null,
      appliesToSegment: null,
      minOrderAmount: null,
      validFrom: '',
      validTo: '',
      priority: 0,
      isActive: true,
    });
    component.save();

    expect(component.hasPercentError).toBe(false);
    expect(lastCreate?.value).toBe(500);
    expect(lastCreate?.validFrom).toBeNull();
    expect(lastCreate?.validTo).toBeNull();
  });

  it('blocks a reversed date window without calling the API', () => {
    component.openCreate();
    component.form.setValue({
      name: 'Дати',
      type: DiscountType.Percent,
      value: 5,
      appliesToTier: null,
      appliesToSegment: null,
      minOrderAmount: null,
      validFrom: '2026-12-31',
      validTo: '2026-12-01',
      priority: 0,
      isActive: true,
    });
    component.save();

    expect(lastCreate).toBeNull();
    expect(component.hasDateError).toBe(true);
  });

  it('deactivates a rule after confirmation', () => {
    component.askDeactivate(PERCENT_RULE);
    expect(component.showDeactivateModal()).toBe(true);

    component.confirmDeactivate();

    expect(deletedId).toBe(1);
    expect(component.showDeactivateModal()).toBe(false);
  });

  it('reactivates a rule with its own values', () => {
    component.reactivate(FIXED_RULE);

    expect(lastUpdate?.id).toBe(2);
    expect(lastUpdate?.body.isActive).toBe(true);
    expect(lastUpdate?.body.type).toBe(DiscountType.Fixed);
    expect(lastUpdate?.body.value).toBe(200);
    expect(lastUpdate?.body.appliesToSegment).toBe('Loyal');
  });
});
