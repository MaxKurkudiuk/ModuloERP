import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  EventEmitter,
  HostListener,
  Input,
  Output,
  inject,
  signal,
} from '@angular/core';

// A single suggestion rendered by the autocomplete. `disabled` marks options
// that are visible but not selectable (e.g. an out-of-stock product).
export interface AutocompleteOption {
  id: number | string;
  label: string;
  disabled?: boolean;
}

// Stage 26: inline product search shared by the Sales order form.
//
// The host owns the text and the selection (controlled component):
// - `value` is the text currently shown in the input;
// - `valueChange` fires on every keystroke;
// - `selectItem` fires when an option is picked with the mouse or Enter.
// The component only manages open/active state, keyboard navigation and the
// case-insensitive filter over the supplied labels.
@Component({
  selector: 'app-ui-autocomplete',
  imports: [],
  templateUrl: './ui-autocomplete.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class UiAutocomplete {
  private readonly host = inject(ElementRef<HTMLElement>);

  @Input() id = 'ui-autocomplete';
  @Input() label = '';
  @Input() placeholder = '';
  @Input() value = '';
  @Input() options: AutocompleteOption[] = [];

  @Output() valueChange = new EventEmitter<string>();
  @Output() selectItem = new EventEmitter<AutocompleteOption['id']>();

  readonly isOpen = signal(false);
  // Index inside the *filtered* list, or -1 when no option is highlighted.
  readonly activeIndex = signal(-1);

  private readonly query = signal('');
  // The option list is unfiltered on focus so a saved selection can be changed;
  // filtering starts as soon as the user types.
  private readonly queryActive = signal(false);

  get listId(): string {
    return `${this.id}-list`;
  }

  activeOptionId(): string | null {
    const option = this.filteredOptions()[this.activeIndex()];
    return option && !option.disabled ? this.optionId(option) : null;
  }

  filteredOptions(): AutocompleteOption[] {
    const options = this.options ?? [];
    const query = this.query().trim().toLowerCase();
    if (!this.queryActive() || query.length === 0) {
      return options;
    }
    return options.filter((option) => option.label.toLowerCase().includes(query));
  }

  optionId(option: AutocompleteOption): string {
    return `${this.id}-option-${option.id}`;
  }

  onFocus(): void {
    this.queryActive.set(false);
    this.query.set('');
    this.activeIndex.set(-1);
    this.isOpen.set(true);
  }

  // Closing on blur covers Tab/click-away; option mousedown prevents the blur
  // itself (and the document listener skips events inside the host).
  onBlur(): void {
    this.close();
  }

  onInput(event: Event): void {
    const text = (event.target as HTMLInputElement | null)?.value ?? '';
    this.query.set(text);
    this.queryActive.set(true);
    this.activeIndex.set(this.firstEnabledIndex());
    this.isOpen.set(true);
    this.valueChange.emit(text);
  }

  onKeydown(event: KeyboardEvent): void {
    switch (event.key) {
      case 'ArrowDown':
        event.preventDefault();
        if (!this.isOpen()) {
          this.onFocus();
        }
        this.move(1);
        return;
      case 'ArrowUp':
        event.preventDefault();
        if (!this.isOpen()) {
          this.onFocus();
        }
        this.move(-1);
        return;
      case 'Enter': {
        if (!this.isOpen()) {
          return;
        }
        // The autocomplete sits inside a form — Enter must not submit it,
        // even when the filtered list has nothing selectable.
        event.preventDefault();
        const option = this.filteredOptions()[this.activeIndex()];
        if (option && !option.disabled) {
          this.select(option);
        }
        return;
      }
      case 'Escape':
        if (this.isOpen()) {
          event.preventDefault();
          this.close();
        }
        return;
    }
  }

  select(option: AutocompleteOption, event?: Event): void {
    if (option.disabled) {
      return;
    }
    event?.preventDefault();
    this.selectItem.emit(option.id);
    this.close();
  }

  @HostListener('document:mousedown', ['$event'])
  onDocumentMousedown(event: MouseEvent): void {
    if (!this.isOpen()) {
      return;
    }
    const target = event.target as Node | null;
    if (target && !this.host.nativeElement.contains(target)) {
      this.close();
    }
  }

  private move(delta: number): void {
    const options = this.filteredOptions();
    if (options.length === 0) {
      return;
    }
    let index = this.activeIndex();
    if (index < 0) {
      // From no selection: ArrowDown starts at the first option, ArrowUp at
      // the last one.
      index = delta > 0 ? -1 : 0;
    }
    for (let step = 0; step < options.length; step++) {
      index = (index + delta + options.length) % options.length;
      if (!options[index].disabled) {
        this.activeIndex.set(index);
        return;
      }
    }
  }

  private firstEnabledIndex(): number {
    return this.filteredOptions().findIndex((option) => !option.disabled);
  }

  private close(): void {
    this.isOpen.set(false);
    this.activeIndex.set(-1);
    this.queryActive.set(false);
    this.query.set('');
  }
}
