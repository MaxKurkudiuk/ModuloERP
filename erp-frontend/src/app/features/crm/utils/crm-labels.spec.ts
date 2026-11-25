import {
  CUSTOMER_STATUSES,
  DISCOUNT_TYPES,
  INTERACTION_TYPES,
  LOYALTY_TIERS,
  customerStatusBadgeClass,
  customerStatusLabel,
  discountTypeLabel,
  interactionTypeIcon,
  interactionTypeLabel,
  loyaltyTierBadgeClass,
  loyaltyTierLabel,
  loyaltyTransactionBadgeClass,
  loyaltyTransactionSignedPoints,
  loyaltyTransactionTypeLabel,
  rfmSegmentBadgeClass,
  rfmSegmentLabel,
} from './crm-labels';
import {
  InteractionType,
  LoyaltyTransactionType,
  RFM_SEGMENTS,
} from '../models/crm.models';

// Locks the Ukrainian vocabulary so a backend enum addition is caught here
// instead of leaking a raw English key into the UI.
describe('crm labels', () => {
  it('labels every customer status with a Ukrainian word', () => {
    for (const status of CUSTOMER_STATUSES) {
      expect(customerStatusLabel(status)).toMatch(/[А-Яа-яІіЇїЄє]/);
      expect(customerStatusBadgeClass(status)).toMatch(/^erp-badge--/);
    }
  });

  it('labels every loyalty tier with a Ukrainian word', () => {
    for (const tier of LOYALTY_TIERS) {
      expect(loyaltyTierLabel(tier)).toMatch(/[А-Яа-яІіЇїЄє]/);
      expect(loyaltyTierBadgeClass(tier)).toMatch(/^erp-badge--/);
    }
  });

  it('labels every RFM segment key', () => {
    for (const segment of RFM_SEGMENTS) {
      expect(rfmSegmentLabel(segment)).toMatch(/[А-Яа-яІіЇїЄє]/);
      expect(rfmSegmentBadgeClass(segment)).toMatch(/^erp-badge--/);
    }
  });

  it('labels every interaction type with an icon', () => {
    for (const type of INTERACTION_TYPES) {
      // "Email" is intentionally Latin; the rest are Ukrainian.
      expect(interactionTypeLabel(type).length).toBeGreaterThan(0);
      expect(interactionTypeIcon(type)).not.toBe('•');
    }
    expect(interactionTypeLabel(InteractionType.Call)).toBe('Дзвінок');
  });

  it('labels both discount types', () => {
    for (const type of DISCOUNT_TYPES) {
      expect(discountTypeLabel(type)).toMatch(/[А-Яа-яІіЇїЄє]/);
    }
  });

  it('labels every loyalty transaction type', () => {
    for (const type of Object.values(LoyaltyTransactionType)) {
      if (typeof type === 'number') {
        expect(loyaltyTransactionTypeLabel(type)).toMatch(/[А-Яа-яІіЇїЄє]/);
      }
    }
  });

  it('signs ledger points from the transaction type', () => {
    // Credits keep their magnitude, debits flip it, Adjust keeps its own sign.
    expect(loyaltyTransactionSignedPoints(LoyaltyTransactionType.Earn, 120)).toBe(120);
    expect(loyaltyTransactionSignedPoints(LoyaltyTransactionType.RestoreRedeem, 50)).toBe(50);
    expect(loyaltyTransactionSignedPoints(LoyaltyTransactionType.Backfill, 30)).toBe(30);
    expect(loyaltyTransactionSignedPoints(LoyaltyTransactionType.Redeem, 80)).toBe(-80);
    expect(loyaltyTransactionSignedPoints(LoyaltyTransactionType.ReverseEarn, 40)).toBe(-40);
    expect(loyaltyTransactionSignedPoints(LoyaltyTransactionType.Adjust, -25)).toBe(-25);
    expect(loyaltyTransactionSignedPoints(LoyaltyTransactionType.Adjust, 25)).toBe(25);
  });

  it('gives every ledger type a badge variant', () => {
    for (const type of Object.values(LoyaltyTransactionType)) {
      if (typeof type === 'number') {
        expect(loyaltyTransactionBadgeClass(type)).toMatch(/^erp-badge--/);
      }
    }
  });
});
