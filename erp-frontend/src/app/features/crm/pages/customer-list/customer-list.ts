import {
  ChangeDetectionStrategy,
  Component,
  OnInit,
  computed,
  inject,
  signal,
} from '@angular/core';
import { RouterLink } from '@angular/router';
import { AuthService } from '../../../../core/services/auth.service';
import { ToastService } from '../../../../core/services/toast.service';
import { readErrorMessage } from '../../../../core/utils/http-error';
import { UiButton } from '../../../../shared/components/ui-button/ui-button';
import { formatDateTime, formatMoney, formatPhone } from '../../../../shared/utils/format';
import { CustomerFormModal } from '../../components/customer-form-modal/customer-form-modal';
import {
  Customer,
  CustomerDetails,
  CustomerStatus,
  LoyaltyTier,
  RFM_SEGMENTS,
  RfmSegment,
} from '../../models/crm.models';
import { CrmService } from '../../services/crm';
import {
  CUSTOMER_STATUSES,
  LOYALTY_TIERS,
  customerStatusBadgeClass,
  customerStatusLabel,
  loyaltyTierBadgeClass,
  loyaltyTierLabel,
  rfmSegmentBadgeClass,
  rfmSegmentLabel,
} from '../../utils/crm-labels';

type SortKey = 'name' | 'ltv' | 'lastOrder';

// Customer list (Stage 21.7): server-side search/filter/sort because the list is
// paged, with the create/edit dialog shared with the customer card.
@Component({
  selector: 'app-customer-list',
  imports: [RouterLink, UiButton, CustomerFormModal],
  templateUrl: './customer-list.html',
  styleUrl: './customer-list.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CustomerList implements OnInit {
  private readonly crm = inject(CrmService);
  private readonly auth = inject(AuthService);
  private readonly toasts = inject(ToastService);

  readonly statuses = CUSTOMER_STATUSES;
  readonly tiers = LOYALTY_TIERS;
  readonly segments = RFM_SEGMENTS;

  readonly rows = signal<Customer[]>([]);
  readonly totalCount = signal(0);
  readonly page = signal(1);
  readonly pageSize = 20;
  readonly totalPages = computed(() =>
    Math.max(1, Math.ceil(this.totalCount() / this.pageSize)),
  );
  readonly rangeLabel = computed(() => {
    const total = this.totalCount();
    if (total === 0) {
      return '';
    }
    const from = (this.page() - 1) * this.pageSize + 1;
    const to = Math.min(this.page() * this.pageSize, total);
    return `${from}–${to} з ${total}`;
  });

  readonly search = signal('');
  readonly statusFilter = signal<CustomerStatus | null>(null);
  readonly tierFilter = signal<LoyaltyTier | null>(null);
  readonly rfmFilter = signal<RfmSegment | null>(null);

  readonly sortKey = signal<SortKey | null>(null);
  readonly sortDir = signal<'asc' | 'desc'>('asc');

  readonly isLoading = signal(true);
  readonly loadError = signal<string | null>(null);

  readonly showForm = signal(false);
  readonly editing = signal<CustomerDetails | null>(null);

  // Creating/editing customers is Admin/Manager on the API; the list only hides
  // the controls. Reads stay open to every authenticated role.
  readonly canManage = computed(() => {
    const role = this.auth.currentUser()?.role;
    return role === 'Admin' || role === 'Manager';
  });

  ngOnInit(): void {
    this.load();
  }

  load(): void {
    this.isLoading.set(true);
    this.loadError.set(null);
    this.crm
      .getCustomers({
        query: this.search().trim() || null,
        status: this.statusFilter(),
        tier: this.tierFilter(),
        rfmSegment: this.rfmFilter(),
        sortBy: this.sortKey(),
        desc: this.sortKey() === null ? null : this.sortDir() === 'desc',
        page: this.page(),
        pageSize: this.pageSize,
      })
      .subscribe({
        next: (paged) => {
          this.rows.set(paged.items);
          this.totalCount.set(paged.totalCount);
          this.isLoading.set(false);
        },
        error: () => {
          this.loadError.set('Не вдалося завантажити клієнтів.');
          this.isLoading.set(false);
        },
      });
  }

  applyFilters(): void {
    this.page.set(1);
    this.load();
  }

  onSearchInput(event: Event): void {
    this.search.set((event.target as HTMLInputElement | null)?.value ?? '');
  }

  onStatusChange(event: Event): void {
    const value = (event.target as HTMLSelectElement | null)?.value ?? '';
    this.statusFilter.set(value === '' ? null : (Number(value) as CustomerStatus));
    this.applyFilters();
  }

  onTierChange(event: Event): void {
    const value = (event.target as HTMLSelectElement | null)?.value ?? '';
    this.tierFilter.set(value === '' ? null : (Number(value) as LoyaltyTier));
    this.applyFilters();
  }

  onRfmChange(event: Event): void {
    const value = (event.target as HTMLSelectElement | null)?.value ?? '';
    this.rfmFilter.set(value === '' ? null : (value as RfmSegment));
    this.applyFilters();
  }

  toggleSort(key: SortKey): void {
    if (this.sortKey() === key) {
      this.sortDir.update((dir) => (dir === 'asc' ? 'desc' : 'asc'));
    } else {
      this.sortKey.set(key);
      this.sortDir.set('asc');
    }
    this.applyFilters();
  }

  sortArrow(key: SortKey): string {
    if (this.sortKey() !== key) {
      return '';
    }
    return this.sortDir() === 'asc' ? '▲' : '▼';
  }

  previousPage(): void {
    if (this.page() <= 1) {
      return;
    }
    this.page.update((page) => page - 1);
    this.load();
  }

  nextPage(): void {
    if (this.page() >= this.totalPages()) {
      return;
    }
    this.page.update((page) => page + 1);
    this.load();
  }

  openCreate(): void {
    this.editing.set(null);
    this.showForm.set(true);
  }

  // The row lacks address/notes, so edit loads the card first (same as suppliers).
  openEdit(row: Customer): void {
    this.crm.getCustomer(row.id).subscribe({
      next: (details) => {
        this.editing.set(details);
        this.showForm.set(true);
      },
      error: (err: unknown) =>
        this.toasts.show(readErrorMessage(err, 'Не вдалося завантажити клієнта.')),
    });
  }

  onSaved(): void {
    const wasEdit = this.editing() !== null;
    this.showForm.set(false);
    this.editing.set(null);
    if (!wasEdit) {
      // The list is ordered by name, so a new row can land on any page.
      this.page.set(1);
    }
    this.load();
  }

  statusLabel(status: CustomerStatus): string {
    return customerStatusLabel(status);
  }

  statusBadge(status: CustomerStatus): string {
    return customerStatusBadgeClass(status);
  }

  tierLabel(tier: LoyaltyTier): string {
    return loyaltyTierLabel(tier);
  }

  tierBadge(tier: LoyaltyTier): string {
    return loyaltyTierBadgeClass(tier);
  }

  segmentLabel(segment: RfmSegment): string {
    return rfmSegmentLabel(segment);
  }

  segmentBadge(segment: RfmSegment): string {
    return rfmSegmentBadgeClass(segment);
  }

  phone(value: string | null): string {
    return value ? formatPhone(value) : '—';
  }

  money(value: number | string): string {
    return formatMoney(value);
  }

  dateTime(value: string | null): string {
    return formatDateTime(value);
  }
}
