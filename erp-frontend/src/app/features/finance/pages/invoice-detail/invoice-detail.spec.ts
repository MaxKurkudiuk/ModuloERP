import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap } from '@angular/router';
import { Observable, of, throwError } from 'rxjs';

import { InvoiceDto, InvoiceItemDto, InvoiceStatus } from '../../models/finance.models';
import { FinanceService } from '../../services/finance';
import { InvoiceDetail } from './invoice-detail';

const INVOICE: InvoiceDto = {
  id: 7,
  number: 'INV-0007',
  orderId: 42,
  customerName: 'ТОВ "Приклад"',
  customerInfo: 'example',
  currency: 'UAH',
  exchangeRate: 1,
  subtotal: 1000,
  totalAmount: 1000,
  status: InvoiceStatus.Issued,
  issuedAt: '2026-12-01T10:00:00Z',
  dueAt: '2026-12-15T10:00:00Z',
  createdAt: '2026-12-01T10:00:00Z',
};

const ITEMS: InvoiceItemDto[] = [
  {
    id: 1,
    invoiceId: 7,
    itemId: 4,
    itemCode: 'SKU-001',
    itemName: 'Ноутбук',
    quantity: 2,
    unitPrice: 500,
    lineTotal: 1000,
  },
];

// Patches URL.createObjectURL/revokeObjectURL and HTMLAnchorElement.click so
// the download can be asserted without touching the real browser APIs.
function mockDownloads(): {
  clicked: { href: string; download: string }[];
  restore: () => void;
} {
  const clicked: { href: string; download: string }[] = [];
  const originalCreate = URL.createObjectURL;
  const originalRevoke = URL.revokeObjectURL;
  const originalClick = HTMLAnchorElement.prototype.click;
  URL.createObjectURL = () => 'blob:mock';
  URL.revokeObjectURL = () => undefined;
  HTMLAnchorElement.prototype.click = function (this: HTMLAnchorElement) {
    clicked.push({ href: this.href, download: this.download });
  };
  return {
    clicked,
    restore: () => {
      URL.createObjectURL = originalCreate;
      URL.revokeObjectURL = originalRevoke;
      HTMLAnchorElement.prototype.click = originalClick;
    },
  };
}

describe('InvoiceDetail', () => {
  let component: InvoiceDetail;
  let fixture: ComponentFixture<InvoiceDetail>;
  let financeStub: {
    getInvoice: (id: number) => Observable<InvoiceDto>;
    getInvoiceItems: (id: number) => Observable<InvoiceItemDto[]>;
    downloadInvoicePdf: (id: number) => Observable<Blob>;
  };

  async function setup(): Promise<void> {
    financeStub = {
      getInvoice: () => of(INVOICE),
      getInvoiceItems: () => of(ITEMS),
      downloadInvoicePdf: () =>
        of(new Blob(['%PDF-1.4'], { type: 'application/pdf' })),
    };
    await TestBed.configureTestingModule({
      imports: [InvoiceDetail],
      providers: [
        { provide: FinanceService, useValue: financeStub },
        {
          provide: ActivatedRoute,
          useFactory: () => ({
            snapshot: { paramMap: convertToParamMap({ id: '7' }) },
          }),
        },
        { provide: Router, useValue: { navigate: () => Promise.resolve(true) } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(InvoiceDetail);
    component = fixture.componentInstance;
    await fixture.whenStable();
  }

  beforeEach(async () => {
    await setup();
  });

  it('should create and load the invoice', () => {
    expect(component).toBeTruthy();
    expect(component.invoice()?.number).toBe('INV-0007');
    expect(component.items()).toHaveLength(1);
  });

  it('renders the PDF download button once the invoice is loaded', () => {
    fixture.detectChanges();
    const button = fixture.nativeElement.querySelector(
      '#btn-download-invoice-pdf',
    ) as HTMLElement;

    expect(button).toBeTruthy();
    expect(button.textContent).toContain('Завантажити PDF накладну');
  });

  it('downloadPdf saves the blob under the invoice file name', async () => {
    const downloads = mockDownloads();
    try {
      component.downloadPdf();

      expect(downloads.clicked).toEqual([
        { href: 'blob:mock', download: 'invoice-7.pdf' },
      ]);
      expect(component.isDownloadingPdf()).toBe(false);
      expect(component.pdfError()).toBeNull();
    } finally {
      // Let the deferred revoke timer fire before restoring the URL mocks.
      await new Promise((resolve) => setTimeout(resolve, 0));
      downloads.restore();
    }
  });

  it('surfaces a Ukrainian error when the PDF request fails', () => {
    financeStub.downloadInvoicePdf = () => throwError(() => new Error('offline'));

    component.downloadPdf();

    expect(component.pdfError()).toBe('Не вдалося завантажити PDF-накладну');
    expect(component.isDownloadingPdf()).toBe(false);
  });
});
