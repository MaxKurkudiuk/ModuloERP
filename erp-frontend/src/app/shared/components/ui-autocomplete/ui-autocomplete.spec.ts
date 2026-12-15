import { Component } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';

import { AutocompleteOption, UiAutocomplete } from './ui-autocomplete';

const OPTIONS: AutocompleteOption[] = [
  { id: 1, label: 'SKU-001 · Ноутбук — 25 000 ₴' },
  { id: 2, label: 'SKU-002 · Миша — 500 ₴' },
  { id: 3, label: 'SKU-003 · Клавіатура — 1 200 ₴', disabled: true },
];

@Component({
  standalone: true,
  imports: [UiAutocomplete],
  template: `
    <app-ui-autocomplete
      id="test-ac"
      label="Товар"
      placeholder="Пошук"
      [options]="options"
      [value]="value"
      (valueChange)="value = $event"
      (selectItem)="selected.push($event)"
    />
  `,
})
class AutocompleteHost {
  options = OPTIONS;
  value = '';
  selected: AutocompleteOption['id'][] = [];
}

describe('UiAutocomplete', () => {
  let fixture: ComponentFixture<AutocompleteHost>;
  let host: AutocompleteHost;

  function input(): HTMLInputElement {
    return fixture.nativeElement.querySelector('#test-ac-input') as HTMLInputElement;
  }

  function options(): HTMLButtonElement[] {
    return Array.from(fixture.nativeElement.querySelectorAll('.erp-menu-item'));
  }

  function focus(): void {
    input().dispatchEvent(new Event('focus'));
    fixture.detectChanges();
  }

  function type(value: string): void {
    input().value = value;
    input().dispatchEvent(new Event('input'));
    fixture.detectChanges();
  }

  function keydown(key: string): void {
    input().dispatchEvent(new KeyboardEvent('keydown', { key, cancelable: true }));
    fixture.detectChanges();
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [AutocompleteHost],
    }).compileComponents();

    fixture = TestBed.createComponent(AutocompleteHost);
    host = fixture.componentInstance;
    await fixture.whenStable();
  });

  it('renders the label and keeps the list closed until focus', () => {
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('.erp-label')?.textContent).toContain('Товар');
    expect(fixture.nativeElement.querySelector('.erp-dropdown')).toBeNull();
  });

  it('opens on focus and renders every option', () => {
    focus();

    expect(fixture.nativeElement.querySelector('#test-ac-list')).not.toBeNull();
    expect(options().length).toBe(3);
    expect(options()[0].textContent).toContain('Ноутбук');
  });

  it('filters options by label without regard to case', () => {
    focus();
    type('миша');

    expect(options().length).toBe(1);
    expect(options()[0].textContent).toContain('Миша');

    type('SKU-003');
    expect(options().length).toBe(1);
    expect(options()[0].textContent).toContain('Клавіатура');
  });

  it('shows an empty state when nothing matches', () => {
    focus();
    type('відсутній');

    expect(options().length).toBe(0);
    expect(fixture.nativeElement.textContent).toContain('Нічого не знайдено');
  });

  it('emits the typed value and highlights the first enabled match', () => {
    focus();
    type('миш');

    expect(host.value).toBe('миш');
    expect(input().value).toBe('миш');
    expect(options()[0].classList).toContain('erp-menu-item--active');
  });

  it('selects an option with the mouse and closes the list', () => {
    focus();
    options()[1].dispatchEvent(
      new MouseEvent('mousedown', { bubbles: true, cancelable: true }),
    );
    fixture.detectChanges();

    expect(host.selected).toEqual([2]);
    expect(fixture.nativeElement.querySelector('.erp-dropdown')).toBeNull();
  });

  it('selects the highlighted option with Enter', () => {
    focus();
    keydown('ArrowDown');
    keydown('Enter');

    expect(host.selected).toEqual([1]);
    expect(fixture.nativeElement.querySelector('.erp-dropdown')).toBeNull();
  });

  it('keeps Enter from submitting the form while the list is open', () => {
    focus();
    type('відсутній');

    const event = new KeyboardEvent('keydown', { key: 'Enter', cancelable: true });
    input().dispatchEvent(event);
    fixture.detectChanges();

    expect(event.defaultPrevented).toBe(true);
    expect(host.selected).toEqual([]);
  });

  it('skips disabled options during keyboard navigation', () => {
    focus();
    keydown('ArrowUp');

    // The last option is disabled, so ArrowUp wraps to the previous one.
    expect(options()[1].classList).toContain('erp-menu-item--active');
    keydown('Enter');
    expect(host.selected).toEqual([2]);
  });

  it('closes on Escape without selecting', () => {
    focus();
    keydown('ArrowDown');
    keydown('Escape');

    expect(fixture.nativeElement.querySelector('.erp-dropdown')).toBeNull();
    expect(host.selected).toEqual([]);
  });

  it('closes when the user clicks outside the component', () => {
    focus();

    document.body.dispatchEvent(new MouseEvent('mousedown', { bubbles: true }));
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('.erp-dropdown')).toBeNull();
  });
});
