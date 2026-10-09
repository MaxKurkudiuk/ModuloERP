import { Component } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';

import { AuthCard } from './auth-card';

@Component({
  imports: [AuthCard],
  template: `<app-auth-card title="Вхід" subtitle="ModuloERP"><p>inner</p></app-auth-card>`,
})
class TestHost {}

describe('AuthCard', () => {
  let fixture: ComponentFixture<TestHost>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [TestHost] }).compileComponents();
    fixture = TestBed.createComponent(TestHost);
    fixture.detectChanges();
    await fixture.whenStable();
  });

  it('renders the title, subtitle and projected content', () => {
    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('h2')?.textContent).toBe('Вхід');
    expect(compiled.textContent).toContain('ModuloERP');
    expect(compiled.textContent).toContain('inner');
  });
});
