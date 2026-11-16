# AGENTS.md

Project rules and conventions for contributing to ModuloERP.

## Frontend UI & Design System Rules

This section documents the **actual** UI patterns extracted from the frontend
(`erp-frontend/src/app`). Ignore the `finance` module — it uses a different dark
theme and is out of scope. All rules below are derived from real code in
`dashboard`, `inventory` (warehouses, stock management), `sales` (orders), `catalog`
(items), and `movements` (operations history) features.

### 1. Framework and CSS

- **Framework**: Angular 21 (standalone components, signals, `OnPush` change detection).
- **CSS engine**: Tailwind CSS v4 (`@import "tailwindcss"` in `src/styles.css`). No custom CSS files are used — all styling is inline Tailwind utility classes in templates.
- **Dark theme**: `ThemeService` toggles `.dark` on `<html>`. Dark overrides live in `src/styles.css` (class-based dark theme). Components keep their existing light-theme classes; dark overrides swap backgrounds/borders/text.
- **Language**: All UI text/messages are in Ukrainian.

### 2. Colour scheme (light theme)

| Purpose | Tailwind class | Example |
|---|---|---|
| Page background | (default, no utility) | `<body>` |
| Card / surface background | `bg-white` | KPI cards, table wrappers, modals |
| Table header background | `bg-slate-50` | `<thead>` |
| Selected / expanded row | `bg-slate-100` | Order detail expansion, warehouse accordion |
| Primary text | `text-slate-800` | Page titles, KPI values, table cell text |
| Secondary text | `text-slate-600` | Checkbox labels, muted info |
| Muted / placeholder text | `text-slate-500` | Table headers, empty states, captions |
| Table header label text | `text-slate-400` | `<th>` labels in nested/detail tables |
| Form label text | `text-slate-700` | `<label>` above inputs |
| Link / action text | `text-blue-600` → hover `text-blue-800` | "Деталі", "Редагувати" links |
| Error banner bg | `bg-red-50` | Error messages |
| Error border | `border-red-200` | Error messages |
| Error text | `text-red-700` | Error messages |
| Success text | `text-green-700` | Inbound movement quantity |
| Warning text | `text-amber-800` | "Потребує повернення коштів" |
| Depleted stock row | `bg-red-50` | Dashboard low-stock row with quantity=0 |
| Loading skeleton | `bg-slate-200` + `animate-pulse` | `h-9 mt-2 rounded` or `h-4 rounded` |

### 3. Page structure and spacing

- **Page wrapper**: `<div class="space-y-6">` — vertical rhythm between sections.
- **Page header**: `<div class="flex items-center justify-between">` containing `<h2 class="text-2xl font-bold text-slate-800">` on the left and an action button on the right.
- **Section card**: `<div class="bg-white rounded-lg border p-6 space-y-4">` — white rounded card with border, inner spacing.
- **Section heading inside card**: `<h3 class="text-lg font-semibold text-slate-800">`.
- **KPI grid**: `<div class="grid grid-cols-1 md:grid-cols-3 gap-6">` — responsive 3-column grid on medium+ screens.
- **KPI card**: `<div class="bg-white rounded-lg border p-6">` with:
  - Caption: `<p class="text-sm text-slate-500">` (e.g. "Товарів у каталозі")
  - Value: `<p class="text-3xl font-bold text-slate-800 mt-2">` (e.g. metric number)
- **Loading skeleton inside KPI card**: `<div class="h-9 mt-2 animate-pulse rounded bg-slate-200" aria-label="Завантаження">`
- **Loading text**: `<p class="text-sm text-slate-500">Завантаження…</p>`
- **Error banner**: `<p class="rounded-md border border-red-200 bg-red-50 px-4 py-3 text-sm text-red-700">`
- **Filter row**: `<div class="flex flex-wrap items-end gap-3">` — filters aligned to bottom, gap between them.
- **Filter label**: `<label class="mb-1 block text-sm font-medium text-slate-700">`
- **Modal body padding**: `px-6 py-4` inside modal content.
- **Modal form spacing**: `<form class="space-y-4">`.
- **Modal action row**: `<div class="flex justify-end gap-3 pt-2">` — Cancel (secondary) left, Save (primary) right.

### 4. Tables

**Standard table wrapper:**
```html
<div class="overflow-x-auto shadow sm:rounded-lg bg-white border border-gray-200">
  <table class="min-w-full divide-y divide-gray-200">
    <thead class="bg-slate-50">
      <tr>
        <th class="px-6 py-3 text-left text-xs font-medium text-slate-500 uppercase tracking-wider">
          ...
        </th>
      </tr>
    </thead>
    <tbody class="bg-white divide-y divide-gray-200">
      <tr class="hover:bg-slate-50 cursor-pointer">
        <td class="px-6 py-4 whitespace-nowrap text-sm text-slate-800">...</td>
      </tr>
    </tbody>
  </table>
</div>
```

**Table header (`<th>`):**
- Padding: `px-6 py-3` (some pages use `px-6 pt-3 pb-4` when there's an action column)
- Text: `text-left` (or `text-right` for numeric), `text-xs`, `font-medium`, `text-slate-500`, `uppercase tracking-wider`
- Sortable headers are `<button>` elements inside `<th>`:
  - `class="inline-flex items-center gap-1 uppercase tracking-wider hover:text-slate-800"`
  - Sort arrow: `{{ sortArrow('key') }}` returns `'▲'` / `'▼'` / `''`

**Table body (`<tbody>`):**
- `bg-white divide-y divide-gray-200`

**Table rows (`<tr>`):**
- `hover:bg-slate-50` — light gray hover
- `cursor-pointer` — when the whole row is clickable
- Expanded/detail row: `class="bg-slate-100"` with `colspan` cells

**Table cells (`<td>`):**
- Padding: `px-6 py-4`
- Text: `whitespace-nowrap text-sm text-slate-800`
- Alignment:
  - Default: `text-left`
  - Numeric/currency: `text-right`
  - Centered: `text-center`
- Empty state: `<td colspan="N" class="px-6 py-8 text-center text-sm text-slate-500">Немає даних для відображення</td>`

**Nested / detail table (inside expanded row):**
- Wrapper: `class="min-w-full divide-y divide-gray-200 rounded-md border border-gray-200 bg-white"`
- Header cells: `px-4 py-2 text-left text-xs font-medium text-slate-400 uppercase tracking-wider border-b border-gray-200`
- Body cells: `px-4 py-2 whitespace-nowrap text-sm text-slate-800` (numeric: `text-right text-center`)

**`UiTable` shared component** (`shared/components/ui-table/`):
- `<table class="min-w-full divide-y divide-gray-200">` inside `overflow-x-auto shadow sm:rounded-lg bg-white border border-gray-200`
- `<thead class="bg-slate-50">`, `<th class="px-6 py-3 text-xs font-medium text-slate-500 uppercase tracking-wider">`
- `<tbody class="bg-white divide-y divide-gray-200">`, `<tr [class]="'hover:bg-slate-50 ' + rowClass(row)">`
- `<td class="px-6 py-4 whitespace-nowrap text-sm text-slate-800">`
- Empty row: `px-6 py-8 text-center text-sm text-slate-500` with text "Немає даних для відображення"
- Null/undefined cell values render as `—`

### 5. Inputs, selects, filters, buttons

**`UiInput` shared component** (`shared/components/ui-input/`):
```html
<div>
  <label class="block text-sm font-medium text-slate-700 mb-1">{{ label }}</label>
  <input class="w-full px-3 py-2 border border-gray-300 rounded-md focus:outline-none focus:ring-2 focus:ring-blue-500" ... />
  <p class="text-red-500 text-sm mt-1">{{ errorMessage }}</p>
</div>
```
- Label: `block text-sm font-medium text-slate-700 mb-1`
- Input: `w-full px-3 py-2 border border-gray-300 rounded-md focus:outline-none focus:ring-2 focus:ring-blue-500`
- Error: `text-red-500 text-sm mt-1`

**Native `<select>` (filters):**
- `class="w-56 rounded-md border border-slate-300 px-3 py-2 text-sm focus:border-blue-500 focus:outline-none"`
- Label above: `label class="mb-1 block text-sm font-medium text-slate-700"`

**Native `<input type="search">` (warehouse search):**
- `class="w-64 rounded-md border border-slate-300 px-3 py-2 text-sm focus:border-blue-500 focus:outline-none"`

**Native `<input type="date">` (movement filters):**
- `class="rounded-md border border-slate-300 px-3 py-2 text-sm focus:border-blue-500 focus:outline-none"`

**Filter form layout (filter bar):**
- Wrapper: `<form class="flex flex-wrap items-end gap-4">` — fields on one horizontal row, wrapping on small screens.
- Each field: wrapped in `<div>` with label above input.
- Label: `<label class="mb-1 block text-sm font-medium text-slate-700">` above each input.
- Text input: `w-full rounded-md border border-slate-300 px-3 py-2 text-sm focus:border-blue-500 focus:outline-none`
- Date input: `w-48 rounded-md border border-slate-300 px-3 py-2 text-sm focus:border-blue-500 focus:outline-none` (fixed compact width, not full-width).
- Select: `w-full rounded-md border border-slate-300 px-3 py-2 text-sm focus:border-blue-500 focus:outline-none`
- Submit button: `<button type="submit" class="px-4 py-2 text-sm font-medium rounded-md bg-blue-600 text-white hover:bg-blue-700">`

Example:
```html
<form (ngSubmit)="onFilterChange()" class="flex flex-wrap items-end gap-4">
  <div>
    <label class="mb-1 block text-sm font-medium text-slate-700">Пошук</label>
    <input type="text" [(ngModel)]="search" [ngModelOptions]="{standalone: true}"
      class="w-full rounded-md border border-slate-300 px-3 py-2 text-sm focus:border-blue-500 focus:outline-none" />
  </div>
  <div>
    <label class="mb-1 block text-sm font-medium text-slate-700">З дати</label>
    <input type="date" [(ngModel)]="fromDate" [ngModelOptions]="{standalone: true}"
      class="w-48 rounded-md border border-slate-300 px-3 py-2 text-sm focus:border-blue-500 focus:outline-none" />
  </div>
  <div>
    <label class="mb-1 block text-sm font-medium text-slate-700">По дату</label>
    <input type="date" [(ngModel)]="toDate" [ngModelOptions]="{standalone: true}"
      class="w-48 rounded-md border border-slate-300 px-3 py-2 text-sm focus:border-blue-500 focus:outline-none" />
  </div>
  <button type="submit" class="px-4 py-2 text-sm font-medium rounded-md bg-blue-600 text-white hover:bg-blue-700">
    Показати
  </button>
</form>
```

**Checkbox:**
- `class="h-4 w-4 rounded border-slate-300"` inside `label.inline-flex cursor-pointer items-center gap-2 text-sm text-slate-600`

**`UiButton` shared component** (`shared/components/ui-button/`):
Base classes (always applied):
```
inline-flex items-center justify-center gap-2 px-4 py-2 text-sm font-medium rounded-md transition-colors
```

Variants:
| Variant | Classes |
|---|---|
| `primary` (default) | `bg-blue-600 hover:bg-blue-700 text-white` |
| `secondary` | `bg-slate-200 hover:bg-slate-300 text-slate-800 border border-slate-300` |
| `danger` | `bg-red-600 hover:bg-red-700 text-white` |
| `success` | `bg-green-600 hover:bg-green-700 text-white` |

Disabled / loading state: `opacity-60 cursor-not-allowed`

Usage in modals:
- Cancel: `<app-ui-button variant="secondary" (click)="showModal.set(false)">Скасувати</app-ui-button>`
- Save: `<app-ui-button type="submit" [isLoading]="isSaving()" [disabled]="isSaving() || form.invalid">Зберегти</app-ui-button>`

Usage in tables:
- "Додати товар" / "Додати склад" / "+ Нове замовлення": primary `UiButton` in page header row.

**Inline action links** (not buttons):
- `class="font-medium text-blue-600 hover:text-blue-800 hover:underline"` (e.g. warehouse name link)
- `class="mt-3 text-sm font-medium text-blue-600 hover:text-blue-800"` (e.g. "Перейти до повного списку")

**Inline icon buttons** (edit/delete):
- Edit: `class="mr-3 hover:opacity-70"` with `✏️` emoji
- Delete: `class="hover:opacity-70"` with `🗑️` emoji

### 6. Status badges / pills

All status badges use the same base shape:
```
inline-flex items-center rounded-full px-2.5 py-0.5 text-xs font-medium
```

**Order status badges** (`sales/order-list`):
| Status | Ukrainian label | Badge classes | Dot classes |
|---|---|---|---|
| `Pending` | "Очікує" | `bg-amber-100 text-amber-800` | `bg-amber-500` |
| `Paid` | "Оплачено" | `bg-green-100 text-green-800` | `bg-green-500` |
| `Shipped` | "Відвантажено" | `bg-blue-100 text-blue-800` | `bg-blue-500` |
| `Cancelled` | "Скасовано" | `bg-red-100 text-red-800` | `bg-red-500` |

Fallback: `bg-slate-100 text-slate-800`

**Movement type badges** (`movements/movement-list`):
| Type | Ukrainian label | Badge classes |
|---|---|---|
| `Inbound` | "Оприбуткування" | `bg-green-100 text-green-800` |
| `Outbound` | "Списання" | `bg-red-100 text-red-800` |
| `Transfer` | "Переміщення" | `bg-blue-100 text-blue-800` |

Fallback: `bg-slate-100 text-slate-800`

**Clickable status badge** (order list status dropdown trigger):
```
inline-flex w-36 cursor-pointer items-center justify-center gap-1 rounded-full px-2.5 py-0.5 text-xs font-medium hover:ring-2 hover:ring-slate-300 <variant classes>
```

**Status dropdown menu:**
- Container: `w-44 rounded-md border border-slate-200 bg-white py-1 shadow-lg`
- Menu items: `flex w-full items-center gap-2 px-3 py-2 text-left text-sm text-slate-700 hover:bg-slate-100`
- Selected marker: `<span class="ml-auto text-blue-600">✓</span>`
- Status dot inside menu item: `<span [class]="'inline-block h-2.5 w-2.5 rounded-full ' + option.dot"></span>`

### 7. Modals

**`UiModal` shared component** (`shared/components/ui-modal/`):
- Backdrop: `fixed inset-0 bg-gray-500 bg-opacity-75 flex items-center justify-center z-50 p-4`
- Panel: `bg-white rounded-lg shadow-xl w-full max-w-lg overflow-hidden`
- Header: `flex items-center justify-between px-6 py-4 border-b`
  - Title: `h3 class="text-lg font-semibold text-slate-800"`
  - Close button: `text-slate-400 hover:text-slate-600 text-2xl leading-none` with `&times;`
- Body: `px-6 py-4` (ng-content)
- ESC key closes modal (`HostListener` on `document:keydown.escape`)

**Modal form pattern** (based on `modal-add-item`, `modal-create-transaction`, `modal-refresh-rates`):
- `<form>` with `grid grid-cols-1 sm:grid-cols-2 gap-4` (2 columns on sm+)
- Each field: `<div>` wrapper with `<label class="mb-1 block text-sm font-medium text-slate-700">` above input
- Action row: `<div class="flex items-end justify-end col-span-full pt-2 gap-3">` — buttons aligned right
- Cancel button: `<app-ui-button variant="secondary" (click)="closeModal()">Скасувати</app-ui-button>`
- Primary button: `<app-ui-button ... class="bg-blue-600 hover:bg-blue-700 text-white px-4 py-2 text-sm font-medium rounded-md transition-colors disabled:opacity-60">Створити</app-ui-button>`
- Error banner: `<p id="error-{form-name}" class="mt-3 text-sm text-red-600">{{ saveError() }}</p>` below form

### 8. Toasts

**`UiToasts` shared component** (`shared/components/ui-toasts/`): used for global notifications
(e.g. "Статус рахунку оновлено на «Оплачено»", "Не вдалося видалити склад").

### 9. Common patterns summary (copy-paste reference)

**Page shell:**
```html
<div class="space-y-6">
  <div class="flex items-center justify-between">
    <h2 class="text-2xl font-bold text-slate-800">Заголовок сторінки</h2>
    <app-ui-button (click)="action()">+ Дія</app-ui-button>
  </div>

  @if (loadError()) {
    <p class="rounded-md border border-red-200 bg-red-50 px-4 py-3 text-sm text-red-700">{{ loadError() }}</p>
  }

  @if (isLoading()) {
    <p class="text-sm text-slate-500">Завантаження…</p>
  } @else {
    <div class="overflow-x-auto shadow sm:rounded-lg bg-white border border-gray-200">
      <table class="min-w-full divide-y divide-gray-200">
        <thead class="bg-slate-50">
          <tr>
            <th class="px-6 py-3 text-left text-xs font-medium text-slate-500 uppercase tracking-wider">
              <button ... class="inline-flex items-center gap-1 uppercase tracking-wider hover:text-slate-800">
                Стовпець{{ sortArrow('key') }}
              </button>
            </th>
          </tr>
        </thead>
        <tbody class="bg-white divide-y divide-gray-200">
          <tr class="hover:bg-slate-50 cursor-pointer">
            <td class="px-6 py-4 whitespace-nowrap text-sm text-slate-800">...</td>
          </tr>
          <tr @empty>
            <td colspan="N" class="px-6 py-8 text-center text-sm text-slate-500">Немає даних для відображення</td>
          </tr>
        </tbody>
      </table>
    </div>
  }
</div>
```

**KPI card:**
```html
<div class="bg-white rounded-lg border p-6">
  <p class="text-sm text-slate-500">Підпис метрики</p>
  <p class="text-3xl font-bold text-slate-800 mt-2">{{ value }}</p>
</div>
```

**Modal form:**
```html
<app-ui-modal [(isOpen)]="showModal" title="Заголовок модалки">
  <form [formGroup]="form" (ngSubmit)="save()" class="space-y-4">
    <app-ui-input [control]="form.controls.name" label="Назва" placeholder="..." />
    @if (saveError()) {
      <p class="text-sm text-red-600">{{ saveError() }}</p>
    }
    <div class="flex justify-end gap-3 pt-2">
      <app-ui-button variant="secondary" (click)="showModal.set(false)">Скасувати</app-ui-button>
      <app-ui-button type="submit" [isLoading]="isSaving()" [disabled]="isSaving() || form.invalid">Зберегти</app-ui-button>
    </div>
  </form>
</app-ui-modal>
```

**Status badge:**
```html
<span [class]="'inline-flex items-center rounded-full px-2.5 py-0.5 text-xs font-medium ' + statusBadgeClass(status)">
  {{ statusLabel(status) }}
</span>
```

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

### Example — filter form with IDs:

```html
<form id="form-invoice-filter" (ngSubmit)="onFilterChange()" class="flex flex-wrap items-end gap-4">
  <div>
    <label class="mb-1 block text-sm font-medium text-slate-700">Пошук</label>
    <input id="input-invoice-search" type="text" [(ngModel)]="search" [ngModelOptions]="{standalone: true}"
      class="w-full rounded-md border border-slate-300 px-3 py-2 text-sm focus:border-blue-500 focus:outline-none" />
  </div>
  <div>
    <label class="mb-1 block text-sm font-medium text-slate-700">З дати</label>
    <input id="input-invoice-from" type="date" [(ngModel)]="fromDate" [ngModelOptions]="{standalone: true}"
      class="w-48 rounded-md border border-slate-300 px-3 py-2 text-sm focus:border-blue-500 focus:outline-none" />
  </div>
  <button id="btn-show-invoices" type="submit" class="px-4 py-2 text-sm font-medium rounded-md bg-blue-600 text-white hover:bg-blue-700">
    Показати
  </button>
</form>
```
