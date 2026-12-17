import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Observable, of, throwError } from 'rxjs';

import { CatalogItem } from '../../../catalog/models/catalog.models';
import { CatalogService } from '../../../catalog/services/catalog';
import { Warehouse } from '../../../inventory/models/inventory.models';
import { InventoryService } from '../../../inventory/services/inventory';
import {
  PagedResult,
  ReorderGenerationResult,
  ReorderRule,
  ReorderRuleQuery,
  ReorderSuggestion,
  SaveReorderRuleRequest,
  Supplier,
  SupplierQuery,
} from '../../models/purchasing.models';
import { PurchasingService } from '../../services/purchasing';
import { ReorderRules } from './reorder-rules';

const RULE_ACTIVE: ReorderRule = {
  id: 3,
  warehouseId: 2,
  warehouseName: 'Основний склад',
  itemId: 7,
  itemCode: 'SKU-007',
  itemName: 'Ноутбук',
  supplierId: 5,
  supplierName: 'ТОВ Металоцентр',
  minQuantity: 5,
  targetQuantity: 20,
  isActive: true,
  createdAt: '2026-11-01T10:00:00Z',
  updatedAt: '2026-11-01T10:00:00Z',
};

const RULE_INACTIVE: ReorderRule = {
  ...RULE_ACTIVE,
  id: 4,
  itemId: 9,
  itemCode: 'SKU-009',
  itemName: 'Мишка',
  minQuantity: 10,
  targetQuantity: 30,
  isActive: false,
};

const SUGGESTION_READY: ReorderSuggestion = {
  ruleId: 3,
  warehouseId: 2,
  warehouseName: 'Основний склад',
  itemId: 7,
  itemCode: 'SKU-007',
  itemName: 'Ноутбук',
  supplierId: 5,
  supplierName: 'ТОВ Металоцентр',
  currentQuantity: 3,
  minQuantity: 5,
  targetQuantity: 20,
  suggestedQuantity: 17,
  unitCost: 500,
  currency: 'UAH',
  canGenerate: true,
  skipReason: null,
};

const SUGGESTION_SKIPPED: ReorderSuggestion = {
  ...SUGGESTION_READY,
  ruleId: 4,
  itemId: 9,
  itemCode: 'SKU-009',
  itemName: 'Мишка',
  currentQuantity: 2,
  minQuantity: 10,
  targetQuantity: 30,
  suggestedQuantity: 0,
  unitCost: null,
  currency: null,
  canGenerate: false,
  skipReason: 'Немає ціни',
};

const GENERATION_RESULT: ReorderGenerationResult = {
  generatedAt: '2026-11-18T12:00:00Z',
  createdOrders: [
    {
      id: 21,
      number: 'PO-2026-000021',
      supplierId: 5,
      supplierName: 'ТОВ Металоцентр',
      warehouseId: 2,
      warehouseName: 'Основний склад',
      itemCount: 1,
      totalAmount: 8500,
      currency: 'UAH',
    },
  ],
  skippedItems: [
    {
      ruleId: 4,
      warehouseId: 2,
      warehouseName: 'Основний склад',
      itemId: 9,
      itemCode: 'SKU-009',
      itemName: 'Мишка',
      reason: 'Немає ціни',
    },
  ],
};

const SUPPLIER: Supplier = {
  id: 5,
  code: 'SUP-001',
  name: 'ТОВ Металоцентр',
  contactPerson: 'Іван Петренко',
  email: 'supplier@example.com',
  phone: '+38 (044) 123-45-67',
  paymentTermsDays: 14,
  currency: 'UAH',
  leadTimeDays: 3,
  minOrderAmount: 1000,
  isActive: true,
  updatedAt: '2026-11-01T10:00:00Z',
};

const WAREHOUSES: Warehouse[] = [{ id: 2, name: 'Основний склад', location: 'Київ' }];

const CATALOG: CatalogItem[] = [
  { id: 7, code: 'SKU-007', name: 'Ноутбук', basePrice: 600 },
  { id: 9, code: 'SKU-009', name: 'Мишка', basePrice: 300 },
];

describe('ReorderRules', () => {
  let component: ReorderRules;
  let fixture: ComponentFixture<ReorderRules>;

  let lastRulesQuery: ReorderRuleQuery | null = null;
  let rulesCalls = 0;
  let suggestionsCalls = 0;
  let lastCreate: SaveReorderRuleRequest | null = null;
  let lastUpdate: { id: number; body: SaveReorderRuleRequest } | null = null;
  let deactivatedId: number | null = null;

  let purchasingStub: {
    getReorderRules: (query?: ReorderRuleQuery) => Observable<ReorderRule[]>;
    getReorderSuggestions: () => Observable<ReorderSuggestion[]>;
    createReorderRule: (request: SaveReorderRuleRequest) => Observable<ReorderRule>;
    updateReorderRule: (id: number, request: SaveReorderRuleRequest) => Observable<ReorderRule>;
    deactivateReorderRule: (id: number) => Observable<void>;
    generateReorderDrafts: () => Observable<ReorderGenerationResult>;
    getSuppliers: (query?: SupplierQuery) => Observable<PagedResult<Supplier>>;
  };

  beforeEach(async () => {
    lastRulesQuery = null;
    rulesCalls = 0;
    suggestionsCalls = 0;
    lastCreate = null;
    lastUpdate = null;
    deactivatedId = null;

    purchasingStub = {
      getReorderRules: (query: ReorderRuleQuery = {}) => {
        lastRulesQuery = query;
        rulesCalls += 1;
        return of([RULE_ACTIVE, RULE_INACTIVE]);
      },
      getReorderSuggestions: () => {
        suggestionsCalls += 1;
        return of([SUGGESTION_READY, SUGGESTION_SKIPPED]);
      },
      createReorderRule: (request) => {
        lastCreate = request;
        return of({ ...RULE_ACTIVE, id: 30 });
      },
      updateReorderRule: (id, request) => {
        lastUpdate = { id, body: request };
        return of({ ...RULE_ACTIVE, id, isActive: request.isActive });
      },
      deactivateReorderRule: (id) => {
        deactivatedId = id;
        return of(void 0);
      },
      generateReorderDrafts: () => of(GENERATION_RESULT),
      getSuppliers: () =>
        of({ items: [SUPPLIER], totalCount: 1, page: 1, pageSize: 100 }),
    };

    const inventoryStub = { getWarehouses: () => of(WAREHOUSES) };
    const catalogStub = { getItems: () => of(CATALOG) };

    await TestBed.configureTestingModule({
      imports: [ReorderRules],
      providers: [
        { provide: PurchasingService, useValue: purchasingStub },
        { provide: InventoryService, useValue: inventoryStub },
        { provide: CatalogService, useValue: catalogStub },
        provideRouter([]),
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(ReorderRules);
    component = fixture.componentInstance;
    await fixture.whenStable();
  });

  function root(): HTMLElement {
    return fixture.nativeElement as HTMLElement;
  }

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('loads rules, suggestions and lookups on init', () => {
    expect(component.rules()).toHaveLength(2);
    expect(component.suggestions()).toHaveLength(2);
    expect(component.warehouses()).toHaveLength(1);
    expect(component.suppliers()).toHaveLength(1);
    expect(component.catalog()).toHaveLength(2);
    expect(lastRulesQuery).toEqual({
      active: null,
      warehouseId: null,
      supplierId: null,
    });
  });

  it('keeps the inactive filter as a real boolean', () => {
    component.onActiveChange({ target: { value: 'inactive' } } as unknown as Event);
    expect(component.activeFilter()).toBe('inactive');
    expect(lastRulesQuery?.active).toBe(false);

    component.onActiveChange({ target: { value: 'active' } } as unknown as Event);
    expect(lastRulesQuery?.active).toBe(true);
  });

  it('forwards the warehouse and supplier filters', () => {
    component.onWarehouseChange({ target: { value: '2' } } as unknown as Event);
    component.onSupplierChange({ target: { value: '5' } } as unknown as Event);

    expect(lastRulesQuery).toEqual({
      active: null,
      warehouseId: 2,
      supplierId: 5,
    });
  });

  it('narrows the loaded rules client-side without another request', () => {
    const before = rulesCalls;
    component.onSearchInput({ target: { value: 'мишка' } } as unknown as Event);

    expect(component.visibleRules().map((rule) => rule.id)).toEqual([4]);
    expect(rulesCalls).toBe(before);

    component.onSearchInput({ target: { value: 'металоцентр' } } as unknown as Event);
    expect(component.visibleRules()).toHaveLength(2);
  });

  it('derives hasActiveFilters and resets every filter', () => {
    expect(component.hasActiveFilters()).toBe(false);

    component.onSearchInput({ target: { value: 'мишка' } } as unknown as Event);
    expect(component.hasActiveFilters()).toBe(true);

    component.onWarehouseChange({ target: { value: '2' } } as unknown as Event);
    component.resetFilters();

    expect(component.search()).toBe('');
    expect(component.activeFilter()).toBe('all');
    expect(component.warehouseFilter()).toBeNull();
    expect(component.supplierFilter()).toBeNull();
    expect(component.hasActiveFilters()).toBe(false);
  });

  it('opens the create modal with empty targets and no active checkbox', () => {
    component.openCreate();
    fixture.detectChanges();

    expect(component.editingId()).toBeNull();
    expect(component.form.controls.minQuantity.value).toBe(0);
    expect(component.form.controls.targetQuantity.value).toBe(1);
    expect(component.form.controls.isActive.value).toBe(true);
    expect(root().querySelector('#input-reorder-rule-active')).toBeNull();
  });

  it('blocks saving while the targets are not selected', () => {
    component.openCreate();
    component.save();

    expect(lastCreate).toBeNull();
    expect(component.form.controls.warehouseId.touched).toBe(true);
    expect(component.warehouseError()).toContain('Оберіть склад');
  });

  it('rejects a target that is not greater than the minimum', () => {
    component.openCreate();
    component.form.controls.warehouseId.setValue(2);
    component.form.controls.itemId.setValue(7);
    component.form.controls.supplierId.setValue(5);
    component.form.controls.minQuantity.setValue(10);
    component.form.controls.targetQuantity.setValue(5);
    fixture.detectChanges();

    expect(component.form.hasError('targetTooSmall')).toBe(true);
    expect(component.targetError()).toContain('більшим за мінімум');
    expect(root().querySelector('#error-reorder-rule-target')).not.toBeNull();

    component.save();
    expect(lastCreate).toBeNull();

    component.form.controls.targetQuantity.setValue(15);
    expect(component.form.hasError('targetTooSmall')).toBe(false);
    expect(component.targetError()).toBe('');
  });

  it('creates a rule with the exact payload', () => {
    component.openCreate();
    component.form.controls.warehouseId.setValue(2);
    component.form.controls.itemId.setValue(7);
    component.form.controls.supplierId.setValue(5);
    component.form.controls.minQuantity.setValue(5);
    component.form.controls.targetQuantity.setValue(20);

    component.save();

    expect(lastCreate).toEqual({
      warehouseId: 2,
      itemId: 7,
      supplierId: 5,
      minQuantity: 5,
      targetQuantity: 20,
      isActive: true,
    });
    expect(component.showModal()).toBe(false);
  });

  it('surfaces the duplicate-pair message from the backend inline', () => {
    purchasingStub.createReorderRule = () =>
      throwError(() => ({
        status: 400,
        error: { detail: 'Правило для цієї пари вже існує.' },
      }));

    component.openCreate();
    component.form.controls.warehouseId.setValue(2);
    component.form.controls.itemId.setValue(7);
    component.form.controls.supplierId.setValue(5);
    component.form.controls.minQuantity.setValue(0);
    component.form.controls.targetQuantity.setValue(5);
    component.save();
    fixture.detectChanges();

    expect(component.saveError()).toBe('Правило для цієї пари вже існує.');
    expect(component.showModal()).toBe(true);
    expect(root().querySelector('#error-reorder-rule-save')?.textContent).toContain(
      'вже існує',
    );
  });

  it('prefills an existing rule, shows the active checkbox and updates it', () => {
    component.openEdit(RULE_ACTIVE);
    fixture.detectChanges();

    expect(component.editingId()).toBe(3);
    expect(component.form.controls.warehouseId.value).toBe(2);
    expect(component.form.controls.itemId.value).toBe(7);
    expect(component.form.controls.supplierId.value).toBe(5);
    expect(component.form.controls.minQuantity.value).toBe(5);
    expect(component.form.controls.targetQuantity.value).toBe(20);
    expect(root().querySelector('#input-reorder-rule-active')).not.toBeNull();

    component.save();

    expect(lastUpdate?.id).toBe(3);
    expect(lastUpdate?.body).toEqual({
      warehouseId: 2,
      itemId: 7,
      supplierId: 5,
      minQuantity: 5,
      targetQuantity: 20,
      isActive: true,
    });
    expect(lastCreate).toBeNull();
  });

  it('deactivates a rule after confirmation', () => {
    component.askDeactivate(RULE_ACTIVE);
    expect(component.showDeactivateModal()).toBe(true);

    component.confirmDeactivate();

    expect(deactivatedId).toBe(3);
    expect(component.showDeactivateModal()).toBe(false);
  });

  it('reactivates a rule through a direct PUT', () => {
    component.activate(RULE_INACTIVE);

    expect(lastUpdate?.id).toBe(4);
    expect(lastUpdate?.body.isActive).toBe(true);
    expect(lastUpdate?.body.minQuantity).toBe(10);
  });

  it('renders suggestions with stock, suggested quantity and skip reason', () => {
    fixture.detectChanges();

    expect(root().querySelector('#stock-reorder-suggestion-3')?.textContent?.trim()).toBe('3');
    expect(root().querySelector('#suggested-reorder-suggestion-3')?.textContent?.trim()).toBe(
      '17',
    );
    expect(root().querySelector('#suggested-reorder-suggestion-4')?.textContent?.trim()).toBe(
      '—',
    );
    expect(root().querySelector('#reason-reorder-suggestion-4')?.textContent).toContain(
      'Немає ціни',
    );
    expect(root().querySelector('#status-reorder-suggestion-3')?.textContent).toContain(
      'Готово',
    );
  });

  it('disables generation when no suggestion can be ordered', () => {
    component.suggestions.set([SUGGESTION_SKIPPED]);
    fixture.detectChanges();

    expect(component.generatableCount()).toBe(0);
    const button = root().querySelector('#btn-generate-reorder-drafts button');
    expect((button as HTMLButtonElement | null)?.disabled).toBe(true);

    component.askGenerate();
    expect(component.showGenerateModal()).toBe(false);
  });

  it('generates drafts, shows the result and refreshes the suggestions', () => {
    const before = suggestionsCalls;

    component.askGenerate();
    expect(component.showGenerateModal()).toBe(true);
    expect(component.generatableCount()).toBe(1);

    component.confirmGenerate();
    fixture.detectChanges();

    expect(component.showGenerateModal()).toBe(false);
    expect(component.generationResult()?.createdOrders).toHaveLength(1);
    expect(suggestionsCalls).toBe(before + 1);
    expect(root().querySelector('#link-reorder-order-21')?.textContent).toContain(
      'PO-2026-000021',
    );
    expect(root().querySelector('#reason-reorder-skipped-4')?.textContent).toContain(
      'Немає ціни',
    );
  });

  it('keeps the generation modal open with an inline error on failure', () => {
    purchasingStub.generateReorderDrafts = () =>
      throwError(() => ({ error: { detail: 'Недостатньо прав.' } }));

    component.askGenerate();
    component.confirmGenerate();
    fixture.detectChanges();

    expect(component.showGenerateModal()).toBe(true);
    expect(component.generateError()).toBe('Недостатньо прав.');
    expect(component.isGenerating()).toBe(false);
    expect(root().querySelector('#error-generate-reorder')?.textContent).toContain(
      'Недостатньо прав',
    );
  });

  it('maps a 403 on the rules list to a role message', () => {
    purchasingStub.getReorderRules = () => throwError(() => ({ status: 403 }));
    component.loadRules();

    expect(component.loadError()).toBe(
      'Доступ лише для адміністратора або менеджера.',
    );
  });

  it('renders empty states for rules and suggestions', () => {
    purchasingStub.getReorderRules = () => of([]);
    purchasingStub.getReorderSuggestions = () => of([]);
    component.loadRules();
    component.loadSuggestions();
    fixture.detectChanges();

    expect(root().querySelector('#empty-reorder-rules')?.textContent).toContain(
      'Немає даних для відображення',
    );
    expect(root().querySelector('#empty-reorder-suggestions')?.textContent).toContain(
      'Немає активних правил',
    );
  });
});
