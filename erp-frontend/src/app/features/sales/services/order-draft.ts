// Stage 26: Local Storage draft of the /sales/create form.
//
// The draft is a convenience cache only — it never reaches the API and the
// backend has no `Draft` order status. Picked lines are stored by id/quantity;
// the visible autocomplete text is rebuilt from the catalog on restore.
export const ORDER_DRAFT_KEY = 'moduloerp:order-create-draft';

export interface OrderDraftItem {
  itemId: number;
  quantity: number;
}

export interface OrderCreateDraft {
  warehouseId: number | null;
  customerId: number | null;
  redeemPoints: number;
  items: OrderDraftItem[];
  // Stage 28 Крок 5: optional delivery prefill. Drafts written by older
  // builds predate these keys, so they are optional (missing = unset).
  shippingProviderId?: number | null;
  deliveryCost?: number | null;
  savedAt: string;
}

function storage(): Storage | null {
  try {
    return typeof localStorage === 'undefined' ? null : localStorage;
  } catch {
    // Access can throw in privacy mode / sandboxed frames.
    return null;
  }
}

export function saveDraft(draft: OrderCreateDraft): void {
  try {
    storage()?.setItem(ORDER_DRAFT_KEY, JSON.stringify(draft));
  } catch {
    // Quota or disabled storage: losing the draft must never break the form.
  }
}

export function loadDraft(): OrderCreateDraft | null {
  const store = storage();
  if (store === null) {
    return null;
  }
  const raw = store.getItem(ORDER_DRAFT_KEY);
  if (raw === null) {
    return null;
  }
  try {
    const parsed: unknown = JSON.parse(raw);
    if (isOrderCreateDraft(parsed)) {
      return parsed;
    }
  } catch {
    // Corrupted JSON is ignored below.
  }
  // Self-heal: a malformed draft must not be re-parsed on every visit.
  try {
    store.removeItem(ORDER_DRAFT_KEY);
  } catch {
    // Ignore storage failures.
  }
  return null;
}

export function clearDraft(): void {
  try {
    storage()?.removeItem(ORDER_DRAFT_KEY);
  } catch {
    // Ignore storage failures.
  }
}

function isOrderCreateDraft(value: unknown): value is OrderCreateDraft {
  if (value === null || typeof value !== 'object') {
    return false;
  }
  const draft = value as Partial<OrderCreateDraft>;
  return (
    isNullableNumber(draft.warehouseId) &&
    isNullableNumber(draft.customerId) &&
    isFiniteNumber(draft.redeemPoints) &&
    typeof draft.savedAt === 'string' &&
    // The delivery prefill is optional: absent (older build) or null.
    isOptionalNullableNumber(draft.shippingProviderId) &&
    isOptionalNullableNumber(draft.deliveryCost) &&
    Array.isArray(draft.items) &&
    draft.items.every(isOrderDraftItem)
  );
}

function isOrderDraftItem(value: unknown): value is OrderDraftItem {
  if (value === null || typeof value !== 'object') {
    return false;
  }
  const item = value as Partial<OrderDraftItem>;
  return isFiniteNumber(item.itemId) && isFiniteNumber(item.quantity);
}

function isNullableNumber(value: unknown): value is number | null {
  return value === null || isFiniteNumber(value);
}

function isOptionalNullableNumber(value: unknown): value is number | null | undefined {
  return value === undefined || isNullableNumber(value);
}

function isFiniteNumber(value: unknown): value is number {
  return typeof value === 'number' && Number.isFinite(value);
}
