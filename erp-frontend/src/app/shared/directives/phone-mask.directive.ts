import { Directive, HostListener, Input, inject } from '@angular/core';
import { NgControl } from '@angular/forms';
import { maskPhoneInput, normalizePhoneDigits } from '../utils/format';

// Live mask for Ukrainian mobiles, used as <input appPhoneMask>.
// Rewrites the bound FormControl value on every keystroke, so the model
// always holds the formatted text ("+38 (084) 342-23-12").
// Set [appPhoneMask]="false" to attach but keep passthrough.
@Directive({
  selector: 'input[appPhoneMask]',
})
export class PhoneMaskDirective {
  @Input() appPhoneMask = true;
  private readonly ngControl = inject(NgControl, { self: true, optional: true });

  @HostListener('input', ['$event'])
  onInput(event: Event): void {
    if (!this.appPhoneMask) {
      return;
    }
    const value = (event.target as HTMLInputElement | null)?.value ?? '';
    const masked = maskPhoneInput(normalizePhoneDigits(value));
    if (masked !== value) {
      this.ngControl?.control?.setValue(masked);
    }
  }
}
