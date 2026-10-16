import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Observable, of, throwError } from 'rxjs';

import { CatalogItem } from '../../models/catalog.models';
import { CatalogService } from '../../services/catalog';
import { ItemList } from './item-list';

const ITEM: CatalogItem = { id: 4, code: 'SKU-001', name: 'Ноутбук', basePrice: 100 };

describe('ItemList', () => {
  let component: ItemList;
  let fixture: ComponentFixture<ItemList>;
  let loads = 0;
  let catalogStub: {
    getItems: () => Observable<CatalogItem[]>;
    createItem: (item: unknown) => Observable<CatalogItem>;
  };

  beforeEach(async () => {
    loads = 0;
    catalogStub = {
      getItems: () => {
        loads++;
        return of([{ ...ITEM }]);
      },
      createItem: () => of({ ...ITEM, id: 100 }),
    };
    await TestBed.configureTestingModule({
      imports: [ItemList],
      providers: [{ provide: CatalogService, useValue: catalogStub }],
    }).compileComponents();

    fixture = TestBed.createComponent(ItemList);
    component = fixture.componentInstance;
    await fixture.whenStable();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('loads items on init', () => {
    expect(component.items()).toHaveLength(1);
    expect(loads).toBe(1);
  });

  it('creates an item and reloads the list', () => {
    let created: unknown = null;
    catalogStub.createItem = (item: unknown) => {
      created = item;
      return of({ ...ITEM, id: 100 });
    };
    component.openModal();
    component.form.controls.code.setValue('SKU-100');
    component.form.controls.name.setValue('Test');
    component.form.controls.basePrice.setValue(10);

    component.save();

    expect(created).toEqual({ code: 'SKU-100', name: 'Test', basePrice: 10 });
    expect(component.showModal()).toBe(false);
    expect(loads).toBe(2);
  });

  it('shows the backend message when the code is taken', () => {
    catalogStub.createItem = () =>
      throwError(() => ({ error: { detail: 'Taken.' } }));
    component.openModal();
    component.form.controls.code.setValue('SKU-001');
    component.form.controls.name.setValue('Test');
    component.form.controls.basePrice.setValue(10);

    component.save();

    expect(component.saveError()).toBe('Taken.');
    expect(component.showModal()).toBe(true);
  });

  it('does not save an invalid form', () => {
    let called = false;
    catalogStub.createItem = () => {
      called = true;
      return of({ ...ITEM, id: 100 });
    };

    component.save();

    expect(called).toBe(false);
    expect(component.form.invalid).toBe(true);
  });

  it('formats prices with the hryvnia sign', () => {
    expect(component.money(25999).replace(/ /g, ' ')).toBe('25 999 ₴');
  });

  it('sorts items by price ascending, then descending on second click', () => {
    component.items.set([
      { id: 1, code: 'SKU-002', name: 'Миша', basePrice: 50 },
      { id: 2, code: 'SKU-001', name: 'Ноутбук', basePrice: 100 },
    ]);

    expect(component.sortedItems().map((i) => i.id)).toEqual([1, 2]);
    component.toggleSort('basePrice');
    expect(component.sortedItems().map((i) => i.id)).toEqual([1, 2]);
    component.toggleSort('basePrice');
    expect(component.sortedItems().map((i) => i.id)).toEqual([2, 1]);
    expect(component.sortArrow('basePrice')).toBe('▼');
  });
});
