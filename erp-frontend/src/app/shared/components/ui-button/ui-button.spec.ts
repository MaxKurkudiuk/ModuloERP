import { ComponentFixture, TestBed } from '@angular/core/testing';

import { UiButton } from './ui-button';

describe('UiButton', () => {
  let component: UiButton;
  let fixture: ComponentFixture<UiButton>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [UiButton],
    }).compileComponents();

    fixture = TestBed.createComponent(UiButton);
    component = fixture.componentInstance;
    await fixture.whenStable();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('renders the secondary variant with a border', () => {
    component.variant = 'secondary';
    expect(component.buttonClasses).toContain('erp-btn--secondary');
  });

  it('renders the warning variant with the warning palette', () => {
    component.variant = 'warning';
    expect(component.buttonClasses).toContain('erp-btn--warning');
  });

  it('renders the success variant green', () => {
    component.variant = 'success';
    expect(component.buttonClasses).toContain('erp-btn--success');
  });

  it('renders the quiet variant for low-emphasis actions', () => {
    component.variant = 'quiet';
    expect(component.buttonClasses).toContain('erp-btn--quiet');
  });
});
