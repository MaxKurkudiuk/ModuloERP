import {
  ORDER_DRAFT_KEY,
  OrderCreateDraft,
  clearDraft,
  loadDraft,
  saveDraft,
} from './order-draft';

function draft(overrides: Partial<OrderCreateDraft> = {}): OrderCreateDraft {
  return {
    warehouseId: 1,
    customerId: 7,
    redeemPoints: 10,
    items: [{ itemId: 4, quantity: 2 }],
    savedAt: '2026-12-07T12:00:00.000Z',
    ...overrides,
  };
}

describe('order draft storage', () => {
  beforeEach(() => {
    localStorage.clear();
  });

  it('returns null when no draft was saved', () => {
    expect(loadDraft()).toBeNull();
  });

  it('round-trips a draft through localStorage', () => {
    const value = draft();

    saveDraft(value);

    expect(loadDraft()).toEqual(value);
    expect(localStorage.getItem(ORDER_DRAFT_KEY)).toContain('"warehouseId":1');
  });

  it('clears the saved draft', () => {
    saveDraft(draft());

    clearDraft();

    expect(localStorage.getItem(ORDER_DRAFT_KEY)).toBeNull();
    expect(loadDraft()).toBeNull();
  });

  it('ignores corrupted JSON and removes the broken key', () => {
    localStorage.setItem(ORDER_DRAFT_KEY, '{not valid json');

    expect(loadDraft()).toBeNull();
    expect(localStorage.getItem(ORDER_DRAFT_KEY)).toBeNull();
  });

  it('ignores a payload with the wrong shape', () => {
    localStorage.setItem(
      ORDER_DRAFT_KEY,
      JSON.stringify({ warehouseId: 1, items: 'nope', savedAt: 42 }),
    );

    expect(loadDraft()).toBeNull();
    expect(localStorage.getItem(ORDER_DRAFT_KEY)).toBeNull();
  });

  it('accepts a draft with no warehouse, customer or picked lines', () => {
    const empty = draft({
      warehouseId: null,
      customerId: null,
      redeemPoints: 0,
      items: [],
    });

    saveDraft(empty);

    expect(loadDraft()).toEqual(empty);
  });

  it('round-trips the optional delivery prefill fields', () => {
    const value = draft({ shippingProviderId: 1, deliveryCost: 150 });

    saveDraft(value);

    expect(loadDraft()).toEqual(value);
    expect(loadDraft()?.shippingProviderId).toBe(1);
    expect(loadDraft()?.deliveryCost).toBe(150);
  });

  it('accepts a draft without the delivery fields (older build)', () => {
    // The base helper predates the Stage 28 delivery keys.
    saveDraft(draft());

    expect(loadDraft()).not.toBeNull();
    expect(loadDraft()?.shippingProviderId).toBeUndefined();
  });

  it('rejects a delivery field with the wrong type', () => {
    localStorage.setItem(
      ORDER_DRAFT_KEY,
      JSON.stringify({ ...draft(), shippingProviderId: 'fast' }),
    );

    expect(loadDraft()).toBeNull();
    expect(localStorage.getItem(ORDER_DRAFT_KEY)).toBeNull();
  });
});
