import { Component, EventEmitter, HostListener, Input, Output } from '@angular/core';

@Component({
  selector: 'app-ui-modal',
  imports: [],
  templateUrl: './ui-modal.html',
  styleUrl: './ui-modal.css',
})
export class UiModal {
  @Input() isOpen = false;
  @Output() isOpenChange = new EventEmitter<boolean>();
  @Input() title = '';
  @Input() id?: string;
  @Input() class?: string;

  @HostListener('document:keydown.escape')
  onEscape(): void {
    if (this.isOpen) {
      this.close();
    }
  }

  close(): void {
    this.isOpenChange.emit(false);
  }
}
