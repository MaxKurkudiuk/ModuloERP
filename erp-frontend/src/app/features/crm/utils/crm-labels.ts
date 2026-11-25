// Ukrainian labels and badge variants for the CRM enums. Backend enums travel
// as numbers except RfmSegment (a stable English key), so every page maps them
// through these helpers instead of hard-coding strings in templates.

import {
  CustomerStatus,
  DiscountType,
  InteractionType,
  LoyaltyTier,
  LoyaltyTransactionType,
  type RfmSegment,
} from '../models/crm.models';

// Dropdown order matches the backend enum declarations.
export const CUSTOMER_STATUSES: readonly CustomerStatus[] = [
  CustomerStatus.Active,
  CustomerStatus.Inactive,
  CustomerStatus.Blocked,
];

export const LOYALTY_TIERS: readonly LoyaltyTier[] = [
  LoyaltyTier.Bronze,
  LoyaltyTier.Silver,
  LoyaltyTier.Gold,
  LoyaltyTier.Platinum,
];

export const INTERACTION_TYPES: readonly InteractionType[] = [
  InteractionType.Call,
  InteractionType.Email,
  InteractionType.Meeting,
  InteractionType.Note,
  InteractionType.Complaint,
];

export const DISCOUNT_TYPES: readonly DiscountType[] = [
  DiscountType.Percent,
  DiscountType.Fixed,
];

export function customerStatusLabel(status: CustomerStatus): string {
  switch (status) {
    case CustomerStatus.Active:
      return 'Активний';
    case CustomerStatus.Inactive:
      return 'Неактивний';
    case CustomerStatus.Blocked:
      return 'Заблокований';
    default:
      return '—';
  }
}

export function customerStatusBadgeClass(status: CustomerStatus): string {
  switch (status) {
    case CustomerStatus.Active:
      return 'erp-badge--success';
    case CustomerStatus.Inactive:
      return 'erp-badge--neutral';
    case CustomerStatus.Blocked:
      return 'erp-badge--danger';
    default:
      return 'erp-badge--neutral';
  }
}

export function loyaltyTierLabel(tier: LoyaltyTier): string {
  switch (tier) {
    case LoyaltyTier.Bronze:
      return 'Бронза';
    case LoyaltyTier.Silver:
      return 'Срібло';
    case LoyaltyTier.Gold:
      return 'Золото';
    case LoyaltyTier.Platinum:
      return 'Платина';
    default:
      return '—';
  }
}

export function loyaltyTierBadgeClass(tier: LoyaltyTier): string {
  switch (tier) {
    case LoyaltyTier.Bronze:
      return 'erp-badge--neutral';
    case LoyaltyTier.Silver:
      return 'erp-badge--info';
    case LoyaltyTier.Gold:
      return 'erp-badge--warning';
    case LoyaltyTier.Platinum:
      return 'erp-badge--purple';
    default:
      return 'erp-badge--neutral';
  }
}

export function rfmSegmentLabel(segment: RfmSegment): string {
  switch (segment) {
    case 'New':
      return 'Новий';
    case 'Champions':
      return 'Чемпіони';
    case 'Loyal':
      return 'Лояльний';
    case 'Potential':
      return 'Потенційний';
    case 'AtRisk':
      return 'Під загрозою';
    case 'Lost':
      return 'Втрачений';
    case 'Regular':
      return 'Звичайний';
    default:
      return '—';
  }
}

export function rfmSegmentBadgeClass(segment: RfmSegment): string {
  switch (segment) {
    case 'New':
      return 'erp-badge--info';
    case 'Champions':
      return 'erp-badge--success';
    case 'Loyal':
      return 'erp-badge--accent';
    case 'Potential':
      return 'erp-badge--info';
    case 'AtRisk':
      return 'erp-badge--warning';
    case 'Lost':
      return 'erp-badge--danger';
    case 'Regular':
      return 'erp-badge--neutral';
    default:
      return 'erp-badge--neutral';
  }
}

export function interactionTypeLabel(type: InteractionType): string {
  switch (type) {
    case InteractionType.Call:
      return 'Дзвінок';
    case InteractionType.Email:
      return 'Email';
    case InteractionType.Meeting:
      return 'Зустріч';
    case InteractionType.Note:
      return 'Нотатка';
    case InteractionType.Complaint:
      return 'Скарга';
    default:
      return '—';
  }
}

export function interactionTypeIcon(type: InteractionType): string {
  switch (type) {
    case InteractionType.Call:
      return '📞';
    case InteractionType.Email:
      return '✉️';
    case InteractionType.Meeting:
      return '🤝';
    case InteractionType.Note:
      return '📝';
    case InteractionType.Complaint:
      return '⚠️';
    default:
      return '•';
  }
}

export function discountTypeLabel(type: DiscountType): string {
  switch (type) {
    case DiscountType.Percent:
      return 'Відсоток';
    case DiscountType.Fixed:
      return 'Фіксована сума';
    default:
      return '—';
  }
}

export function loyaltyTransactionTypeLabel(type: LoyaltyTransactionType): string {
  switch (type) {
    case LoyaltyTransactionType.Earn:
      return 'Нараховано';
    case LoyaltyTransactionType.Redeem:
      return 'Списано';
    case LoyaltyTransactionType.ReverseEarn:
      return 'Сторно нарахування';
    case LoyaltyTransactionType.RestoreRedeem:
      return 'Повернено бали';
    case LoyaltyTransactionType.Adjust:
      return 'Коригування';
    case LoyaltyTransactionType.Backfill:
      return 'Перенесення';
    default:
      return '—';
  }
}

// Ledger rows store positive points; the type decides the direction, except
// Adjust, which is the one signed entry (negative = debit).
export function loyaltyTransactionSignedPoints(
  type: LoyaltyTransactionType,
  points: number,
): number {
  switch (type) {
    case LoyaltyTransactionType.Redeem:
    case LoyaltyTransactionType.ReverseEarn:
      return -Math.abs(points);
    case LoyaltyTransactionType.Adjust:
      return points;
    case LoyaltyTransactionType.Earn:
    case LoyaltyTransactionType.RestoreRedeem:
    case LoyaltyTransactionType.Backfill:
    default:
      return Math.abs(points);
  }
}

export function loyaltyTransactionBadgeClass(type: LoyaltyTransactionType): string {
  switch (type) {
    case LoyaltyTransactionType.Earn:
    case LoyaltyTransactionType.RestoreRedeem:
    case LoyaltyTransactionType.Backfill:
      return 'erp-badge--success';
    case LoyaltyTransactionType.Redeem:
      return 'erp-badge--warning';
    case LoyaltyTransactionType.ReverseEarn:
      return 'erp-badge--danger';
    case LoyaltyTransactionType.Adjust:
      return 'erp-badge--info';
    default:
      return 'erp-badge--neutral';
  }
}
