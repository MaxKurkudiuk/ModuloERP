import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Observable, of, throwError } from 'rxjs';

import { Dashboard } from './dashboard';
import { AnalyticsSummary } from './models/dashboard.models';
import { AnalyticsService } from './services/analytics';

const SUMMARY: AnalyticsSummary = {
  itemsCount: 4,
  warehousesCount: 2,
  activeOrdersThisMonth: 7,
};

describe('Dashboard', () => {
  let component: Dashboard;
  let fixture: ComponentFixture<Dashboard>;
  let analyticsStub: { getSummary: () => Observable<AnalyticsSummary> };

  beforeEach(async () => {
    analyticsStub = { getSummary: () => of({ ...SUMMARY }) };
    await TestBed.configureTestingModule({
      imports: [Dashboard],
      providers: [{ provide: AnalyticsService, useValue: analyticsStub }],
    }).compileComponents();

    fixture = TestBed.createComponent(Dashboard);
    component = fixture.componentInstance;
    await fixture.whenStable();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('loads the KPI summary on init', () => {
    expect(component.summary()).toEqual(SUMMARY);
    expect(component.isLoadingSummary()).toBe(false);
    expect(component.summaryError()).toBeNull();
  });

  it('shows an inline error when metrics are unreachable', () => {
    analyticsStub.getSummary = () => throwError(() => new Error('offline'));

    component.loadSummary();

    expect(component.summary()).toBeNull();
    expect(component.summaryError()).toBe('Не вдалося завантажити метрики.');
    expect(component.isLoadingSummary()).toBe(false);
  });

  it('renders no test playground, only the warnings block', () => {
    fixture.detectChanges();
    const text = (fixture.nativeElement as HTMLElement).textContent ?? '';

    expect(text).not.toContain('Тест спільного шару');
    expect(text).not.toContain('Відкрити модалку');
    expect(text).toContain('Критичні залишки (Потребують оприбуткування)');
  });
});
