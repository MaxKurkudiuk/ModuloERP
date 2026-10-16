import { ComponentFixture, TestBed } from '@angular/core/testing';

import { UiTable } from './ui-table';

describe('UiTable', () => {
  let component: UiTable;
  let fixture: ComponentFixture<UiTable>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [UiTable],
    }).compileComponents();

    fixture = TestBed.createComponent(UiTable);
    component = fixture.componentInstance;
    await fixture.whenStable();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('aligns cells explicitly, defaulting numbers right and text left', () => {
    expect(component.cellAlign({ key: 'q', label: 'Q', align: 'center' })).toBe('text-center');
    expect(component.cellAlign({ key: 'n', label: 'N', type: 'number' })).toBe('text-right');
    expect(component.cellAlign({ key: 't', label: 'T' })).toBe('text-left');
  });

  it('applies no row class by default', () => {
    expect(component.rowClass({ quantity: 0 })).toBe('');
  });
});
