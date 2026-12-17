# AGENTS.md

Project rules and conventions for contributing to ModuloERP.

## Frontend UI & Design System Rules

This section documents the **actual** UI patterns used in `erp-frontend/src/app`
across every feature module (`dashboard`, `catalog`, `inventory`, `sales`,
`movements`, `purchasing`, `finance`, `profile`, `auth`).

### 1. Framework and CSS

- **Framework**: Angular 21 (standalone components, signals, `OnPush` change detection).
- **CSS engine**: Tailwind CSS v4 (`@import "tailwindcss"` in `src/styles.css`).
- **Styling model**: three layers, in this order:
  1. **Design tokens** — CSS custom properties on `:root`, overridden under `.dark`.
     All colours come from these (`--erp-surface`, `--erp-text`, `--erp-border`,
     `--erp-link`, `--erp-alert-*`, `--erp-badge-*`, …).
  2. **Semantic `erp-*` component classes** in `@layer components`. Layout/spacing is
     `@apply`-ed; colours are read from the token variables (`var(--erp-*)`), never
     `@apply bg-white`, so the `.dark` flip is automatic.
  3. **Dark-theme shims** at the bottom of `styles.css` for the handful of raw
     utilities that must keep per-instance meaning (see section 9).
- **Never** introduce a new raw utility palette (`bg-white`, `text-slate-800`,
  `border-gray-200`) for a themed surface, text or border. Use the `erp-*` class.
  Utilities remain fine for **layout** (`flex`, `grid`, `gap-3`, `w-56`, `mt-2`) and
  for **per-instance overrides** — the utilities layer beats the components layer, so
  `erp-card w-96`, `erp-td erp-td--right font-medium`, `bg-red-50` etc. still win.
- **Dark theme**: `ThemeService` toggles `.dark` on `<html>`; only the token block
  changes. Components never contain `.dark:` variants.
- **Language**: All UI text/messages are in Ukrainian.

### 2. Design tokens (`:root` / `.dark`)

| Group | Tokens | Purpose |
|---|---|---|
| Surfaces | `--erp-surface`, `--erp-surface-muted`, `--erp-surface-subtle`, `--erp-surface-raised`, `--erp-row-hover`, `--erp-backdrop` | Cards, page background, hover rows, modal backdrop |
| Borders | `--erp-border`, `--erp-border-strong` | Card/table borders, stronger separators |
| Text | `--erp-text`, `--erp-text-muted`, `--erp-text-subtle`, `--erp-text-faint` | Primary → faint text |
| Links/actions | `--erp-link`, `--erp-link-hover`, `--erp-danger`, `--erp-danger-hover`, `--erp-success`, `--erp-success-hover` | Links, destructive/success actions |
| Feedback | `--erp-field-error` | Inline form errors |
| Alerts | `--erp-alert-{error,warning,success,info}-{bg,border,text}` | Banner backgrounds/borders/text |
| Badges | `--erp-badge-{success,warning,info,danger,neutral,accent,purple}-{bg,fg}` | Status pill colours |

Adding a colour means adding a token in **both** `:root` and `.dark`, then a class
that reads it. Do not hardcode hex values inside `@layer components` except for the
brand-blue button/pager fills (`bg-blue-600`), which intentionally stay constant.

### 3. Page structure

| Purpose | Class |
|---|---|
| Page wrapper | `erp-page` (`space-y-6`) |
| Page header row | `erp-page-header` (flex, space-between) |
| Page title (`h2`) | `erp-page-title` |
| Section card | `erp-card` (rounded, border, `p-6`, `space-y-4`) |
| Card without inner spacing | `erp-card-flat` |
| Section heading (`h3`) | `erp-section-title` |
| KPI caption | `erp-kpi-label` |
| KPI value | `erp-kpi-value` |
| Loading skeleton | `erp-skeleton` + a height utility (`h-4`, `h-9 mt-2`) |
| Loading text | `erp-muted` |
| Error banner | `erp-alert erp-alert--error` |
| Warning banner | `erp-alert erp-alert--warning` |
| Success banner | `erp-alert erp-alert--success` |
| Filter/toolbar row | `erp-toolbar` (`flex flex-wrap items-end gap-4`) |
| Header breadcrumb trail | `erp-breadcrumbs` (`erp-breadcrumb` + `erp-breadcrumb--current` + `erp-breadcrumb-sep`) |
| Muted/secondary text | `erp-muted` |
| Body text | `erp-text` |
| Small caption | `erp-faint` |
| Value text | `erp-value` |
| Success / danger / warning text | `erp-text-success`, `erp-text-danger`, `erp-text-warning` |
| Divided definition list | `erp-divide` on the wrapper |

### 4. Tables

```html
<div class="erp-table-wrap">
  <table id="table-feature" class="erp-table">
    <thead class="erp-thead">
      <tr>
        <th class="erp-th">Назва</th>
        <th class="erp-th erp-th--right">Сума</th>
        <th class="erp-th erp-th--center">Статус</th>
      </tr>
    </thead>
    <tbody class="erp-tbody">
      <tr class="erp-tr cursor-pointer">
        <td class="erp-td">…</td>
        <td class="erp-td erp-td--right">…</td>
        <td class="erp-td erp-td--wrap">…</td>
      </tr>
    </tbody>
  </table>
</div>
```

- `erp-tr` sets **only** the hover background (no base background) so `rowClass`
  utilities such as `bg-red-50` still win.
- Sortable header: `<th class="erp-th"><button type="button" class="erp-th-sort">…{{ sortArrow('key') }}</button></th>`.
  Add `erp-th--sortable` to a `<th>` that is itself clickable.
- Expanded/detail row: `<tr class="erp-row-expanded"><td colspan="N" class="px-6 py-4">…</td></tr>`.
- Nested table: `<table class="erp-subtable">` with `erp-subth` / `erp-subtd`
  (`erp-subth--right`, `erp-subth--center`, `erp-subtd--right`, `erp-subtd--center`).
- Empty state: `<td colspan="N" class="erp-empty">Немає даних для відображення</td>`.
- Muted cell text: add `erp-td--muted`.

**`UiTable` shared component** renders exactly this structure (`erp-table-wrap`,
`erp-table`, `erp-thead`, `erp-th`, `erp-tbody`, `erp-tr`, `erp-td`, `erp-empty`)
and still accepts `rowClass` for per-row utilities.

### 5. Inputs, selects, buttons

- **`UiInput`** renders `erp-label` + `erp-field w-full` + `erp-field-error`.
- **Native inputs/selects/textareas**: `class="erp-field"` (+ width utility such as
  `w-56`, `w-48`, `w-full`).
- **Labels above fields**: `class="erp-label"`.
- **Inline field error**: `erp-field-error`.
- **Checkbox/radio label**: `class="erp-check-label"`, control `class="erp-checkbox"`.
- **Form row inside a form array**: `erp-form-row`; footer row: `erp-form-footer`.
- **Autocomplete dropdown**: `erp-dropdown`; each option: `erp-menu-item`.
- **Info panel inside a form**: `erp-panel-info`.
- **Read-only value pill**: `erp-pill`.
- **Unified control height**: every `.erp-field` / `.erp-btn` inside `.erp-toolbar` and
  `.erp-page-header` is fixed at 38px (`height: 2.375rem` in `styles.css`), so native
  select/date controls never drift from inputs and buttons in the same row.

**`UiButton`** applies `erp-btn` plus one variant class:

| Variant | Class |
|---|---|
| `primary` (default) | `erp-btn--primary` |
| `secondary` | `erp-btn--secondary` |
| `warning` | `erp-btn--warning` |
| `danger` | `erp-btn--danger` |
| `success` | `erp-btn--success` |
| `quiet` | `erp-btn--quiet` |

Disabled/loading state is handled inside `erp-btn`.

- **`quiet`** is the low-emphasis action (e.g. «Скинути»): bind `[disabled]` to "nothing to
  act on" — disabled renders a readable muted chip (subtle text on a light fill, soft border,
  `opacity: 0.75`), enabled renders the white outline with contrast text, hover adds a light
  blue accent. Reserve `primary` for the page's target actions (exports, create).

**Inline actions:**
- Text link / action: `class="erp-link"`; add `erp-link--success` / `erp-link--danger`
  for semantic actions. `erp-btn-link` for a link styled as a small button.
- Icon button (✏️ / 🗑️): `class="erp-icon-btn"`; destructive icon `erp-icon-danger`.
- Disabled modifier where needed: `disabled:opacity-60`.

### 6. Status badges

```html
<span class="erp-badge" [class]="statusBadgeClass(status)">{{ statusLabel(status) }}</span>
```

`statusBadgeClass()` returns one of:
`erp-badge--success`, `erp-badge--warning`, `erp-badge--info`, `erp-badge--danger`,
`erp-badge--neutral`, `erp-badge--muted`, `erp-badge--accent`, `erp-badge--purple`.

Angular merges the static `class` with `[class]`, so `erp-badge` + variant works.
Do not build the whole string in TypeScript; keep `erp-badge` static and bind only
the variant.

- **Clickable status dropdown trigger**: `erp-badge erp-badge--select w-36` + variant.
- **Status dot**: `class="erp-dot <colour utility>"` (dots keep `bg-*-500`).
- **Dropdown menu**: `erp-menu` (+ width utility); items `erp-menu-item`.

### 7. Modals

**`UiModal`** renders `erp-modal-backdrop`, `erp-modal-panel` (accepts an optional
`class` for width), `erp-modal-header`, `erp-modal-title`, `erp-modal-close`,
`erp-modal-body`. ESC and backdrop click close it.

Inside a modal:
- Two-column form: `class="grid grid-cols-1 sm:grid-cols-2 gap-4"`.
- Action row: `class="erp-modal-footer"` (add `sm:col-span-2` inside a grid form).
- Dismiss control for a card-style result panel: `erp-modal-close`.

### 8. Toasts

**`UiToasts`** renders `erp-toast` items in a fixed bottom-right stack. Mount it once
per page that needs notifications (`<app-ui-toasts></app-ui-toasts>`).

### 9. Allowed raw utilities (dark shims)

A short block at the bottom of `styles.css` themes the remaining raw utilities. They
are intentional and should not be "cleaned up" without replacing the source usage:

| Utility | Where | Why it stays |
|---|---|---|
| `bg-red-50` | `dashboard.ts` `lowStockRowClass` | Depleted-stock row marker |
| `bg-slate-100` | `transactions.html` read-only amount field | Disabled-field look |
| `text-green-700` / `text-red-700` / `text-blue-700` | `movement-list.ts` `quantityClass` | Signed movement amounts |
| `text-slate-800` / `text-slate-900` / `text-blue-600` | a few inline emphasis spans | Per-instance emphasis |

The **sidebar** is permanently dark chrome (`bg-slate-900`, `border-slate-700`,
`text-slate-400`); it is intentionally not token-driven and does not flip with the
theme.


## 1a. HTML ID Conventions

IDs follow kebab-case naming with a page-scoped prefix pattern: `page-{feature}-{element}`.

| Element Type | ID Pattern | Example |
|---|---|---|
| Page wrapper | `page-{feature}` | `page-invoices`, `page-dashboard` |
| Page heading | `heading-{feature}` | `heading-invoices`, `heading-dashboard` |
| Table | `table-{feature}` | `table-invoices`, `table-orders`, `table-transactions` |
| Form | `form-{feature}-{purpose}` | `form-invoice-filter`, `form-login`, `form-create-transaction` |
| Filter input | `input-{feature}-{field}` | `input-invoice-search`, `input-rate-currency` |
| Button | `btn-{feature}-{action}` | `btn-add-order`, `btn-save-item`, `btn-refresh-rates` |
| Modal | `modal-{feature}` | `modal-add-item`, `modal-confirm-invoice`, `modal-warehouse-form` |
| Section/card | `section-{feature}` or `kpi-{metric}` | `section-low-stock`, `kpi-income`, `kpi-expenses` |
| Error message | `error-{feature}` or `error-{feature}-{field}` | `error-items-count`, `error-rates` |
| Loading state | `loading-{feature}` or `loading-{feature}-{field}` | `loading-items-count`, `loading-low-stock` |
| Empty state | `empty-{feature}` | `empty-items`, `empty-orders`, `empty-transactions` |
| Navigation link | `nav-{feature}` | `nav-dashboard`, `nav-finance-invoices`, `nav-finance-summary` |
| Pagination | `pagination-{feature}` | `pagination-invoices`, `pagination-orders` |
| Sidebar | `sidebar`, `sidebar-nav`, `sidebar-logo` | `sidebar`, `sidebar-nav`, `sidebar-logo` |
| Header | `header`, `page-title`, `user-menu-button` | `header`, `page-title`, `user-menu-button` |

### Shared component ID support

- **`ui-table`**: Accepts `@Input() id` → applied to `<table [attr.id]="id">`
- **`ui-modal`**: Accepts `@Input() id` → applied to backdrop `<div [attr.id]="id">`
- **`ui-input`**: Accepts `@Input() id` → applied to `<input [attr.id]="id">`
- **`ui-button`**: Accepts `@Input() id` → applied to `<button [attr.id]="id">`

### 🔴 Правило: додавайте ID, якщо ще немає

При створенні нових сторінок, компонентів, форм, таблиць, модальних вікон, кнопок, полів вводу, секцій та навігаційних посилань завжди перевіряйте, чи має елемент унікальний `id`. Якщо немає — додайте його за патерном `page-{feature}-{element}`.

**Чому це обов'язково:**
- Щоб тести (E2E/playwright) могли надійно знаходити елементи за `id` замість хiperéких CSS-селекторів.
- Щоб умовне оформлення та JS-контроли могли цільово вićнуватися на конкретні елементи.
- Щоб уникнути дублювань і конфліктів імен у DOM.

**Як додавати:**
1. Виберіть відповідний префікс з таблиці вище (`page-`, `table-`, `form-`, `btn-`, `modal-`, тощо).
2. Додайте `id="..."` безпосередньо до елементу в шаблоні.
3. Для shared-компонентів (`ui-table`, `ui-modal`, `ui-input`, `ui-button`) передавайте `id` як `@Input()`.

**Приклад додавання ID на нову сторінку:**

```html
<!-- ❌ Неправильно — немає id -->
<div class="space-y-6">
  <h2 class="text-2xl font-bold text-slate-800">Нова сторінка</h2>
  <table class="min-w-full divide-y divide-gray-200">...</table>
</div>

<!-- ✅ Правильно — є id -->
<div id="page-new-feature" class="space-y-6">
  <h2 id="heading-new-feature" class="text-2xl font-bold text-slate-800">Нова сторінка</h2>
  <table id="table-new-feature" class="min-w-full divide-y divide-gray-200">...</table>
</div>
```

### Example — filter toolbar with IDs:

```html
<!-- ✅ Правильно — миттєві фільтри + тиха кнопка «Скинути» (еталон: /movements) -->
<div id="filter-invoices" class="erp-toolbar gap-3">
  <div>
    <label class="erp-label" for="input-invoice-search">
      Пошук
    </label>
    <input id="input-invoice-search" type="text" [value]="search()" (input)="onSearchInput($event)"
      placeholder="Номер, клієнт, замовлення" class="erp-field w-full" />
  </div>
  <div>
    <label class="erp-label" for="input-invoice-from">
      З дати
    </label>
    <input id="input-invoice-from" type="date" [value]="fromDate()" (change)="onFromDateChange($event)"
      class="erp-field w-48" />
  </div>
  <app-ui-button id="btn-reset-invoices" variant="quiet" [disabled]="!hasActiveFilters()" (click)="resetFilters()">
    <svg class="h-4 w-4 shrink-0" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8"
      stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
      <path d="M3 12a9 9 0 1 0 9-9 9.75 9.75 0 0 0-6.74 2.74L3 8" />
      <path d="M3 3v5h5" />
    </svg>
    Скинути
  </app-ui-button>
</div>
```

**Правила тулбара фільтрів (еталон — `/movements`):**

- Панель — `<div id="filter-{feature}" class="erp-toolbar gap-3">`; жодного `<form>`/`ngSubmit`
  і кнопки «Показати»/«Знайти».
- Фільтри застосовуються миттєво: селекти та дати — `[value]` + `(change)`, текстовий пошук —
  `[value]` + `(input)` (без `ngModel` у фільтрах).
- Кнопка скидання — `UiButton variant="quiet"` з `id="btn-reset-{feature}"` та
  `[disabled]="!hasActiveFilters()"`; `hasActiveFilters` — computed по всіх полях фільтра,
  `resetFilters()` очищає всі поля та перезавантажує список.
- Серверний текстовий пошук дебаунситься 300 мс через `createDebouncer`
  (`shared/utils/debounce.ts`): `schedule()` на кожен keystroke, `cancel()` у миттєвих
  контролів (селекти/дати/скидання) та в `ngOnDestroy`.
