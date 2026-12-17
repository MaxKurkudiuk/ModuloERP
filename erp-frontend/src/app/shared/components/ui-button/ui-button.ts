import { Component, Input } from '@angular/core';

// quiet: low-emphasis action (reset/cancel); muted while disabled,
// armed outline once the template enables it.
export type ButtonVariant =
  | 'primary'
  | 'secondary'
  | 'warning'
  | 'danger'
  | 'success'
  | 'quiet';

const VARIANT_CLASSES: Record<ButtonVariant, string> = {
  primary: 'erp-btn--primary',
  secondary: 'erp-btn--secondary',
  warning: 'erp-btn--warning',
  danger: 'erp-btn--danger',
  success: 'erp-btn--success',
  quiet: 'erp-btn--quiet',
};

@Component({
  selector: 'app-ui-button',
  imports: [],
  templateUrl: './ui-button.html',
  styleUrl: './ui-button.css',
})
export class UiButton {
  @Input() variant: ButtonVariant = 'primary';
  @Input() isLoading = false;
  @Input() disabled = false;
  @Input() type: 'button' | 'submit' = 'button';
  @Input() id?: string;

  get buttonClasses(): string {
    const variant = VARIANT_CLASSES[this.variant] ?? VARIANT_CLASSES['primary'];
    return `erp-btn ${variant}`;
  }
}
