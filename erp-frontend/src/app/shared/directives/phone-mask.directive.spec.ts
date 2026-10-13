import { Component } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { FormControl, ReactiveFormsModule } from '@angular/forms';

import { PhoneMaskDirective } from './phone-mask.directive';

@Component({
  template: `<input [formControl]="control" [appPhoneMask]="enabled" />`,
  imports: [ReactiveFormsModule, PhoneMaskDirective],
})
class MaskHost {
  readonly control = new FormControl('');
  enabled = true;
}

function typeText(fixture: ComponentFixture<MaskHost>, text: string): void {
  const input = fixture.nativeElement.querySelector('input') as HTMLInputElement;
  input.value = text;
  input.dispatchEvent(new Event('input'));
}

describe('PhoneMaskDirective', () => {
  let fixture: ComponentFixture<MaskHost>;
  let host: MaskHost;

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [MaskHost] }).compileComponents();
    fixture = TestBed.createComponent(MaskHost);
    host = fixture.componentInstance;
  });

  it('formats digits progressively as the user types', () => {
    fixture.detectChanges();
    typeText(fixture, '084');
    expect(host.control.value).toBe('+38 (084');
    typeText(fixture, '+38 (084342');
    expect(host.control.value).toBe('+38 (084) 342');
    typeText(fixture, '+38 (084) 342-23-12');
    expect(host.control.value).toBe('+38 (084) 342-23-12');
  });

  it('keeps the country prefix stable mid-typing', () => {
    fixture.detectChanges();
    typeText(fixture, '+38 (0843');
    expect(host.control.value).toBe('+38 (084) 3');
  });

  it('normalizes a pasted international number', () => {
    fixture.detectChanges();
    typeText(fixture, '+380843422312');
    expect(host.control.value).toBe('+38 (084) 342-23-12');
  });

  it('clears back to empty instead of leaving a stub', () => {
    fixture.detectChanges();
    typeText(fixture, '+38 (084');
    typeText(fixture, '');
    expect(host.control.value).toBe('');
  });

  it('passes input through untouched when disabled', () => {
    host.enabled = false;
    fixture.detectChanges();
    typeText(fixture, '234234');
    expect(host.control.value).toBe('234234');
  });
});
