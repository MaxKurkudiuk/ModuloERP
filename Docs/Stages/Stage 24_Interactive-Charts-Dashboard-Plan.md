# 📋 План: Інтерактивні графіки та дашборди (Stage 24)

Цей етап додає візуальну аналітику на головну сторінку дашборду: інтеграція бібліотеки графіків, динаміка продажів по днях/місяцях і кругова діаграма частоти замовлень по складах. Графіки читають із денормалізованих read models (Stage 22), а не роблять крос-контекстні join-и на льоту.

> Джерело вимог: `Docs/Project upgrade plan_01.txt`, п. 3.1 «Інтерактивні графіки та дашборди»:
> * інтеграція бібліотеки графіків (наприклад, Chart.js або Ngx-charts) на сторінку дашборду;
> * візуалізація динаміки продажів по днях/місяцях, кругові діаграми частоти замовлень по складах.

> **Стан на старт (після Stage 23):** дашборд має `GET /api/analytics/summary` (KPI-картки) і `GET /api/analytics/low-stock` (Stage 16); Stage 22 додає read models `analytics` (`OrderReadModels`, `StockLevelReadModels`), Stage 23 — гарантовану доставку подій. У проєкті є Angular-дашборд (`erp-frontend/src/app/features/dashboard`), shared-компоненти (`UiTable`, `UiButton`, `UiModal`), палітра темної теми, `formatCurrency` (Stage 19), інтеграційні тести на Testcontainers PostgreSQL. Усі тексти UI — українською; таблиці консистентні у світлій і темній темах.

---

## 🧭 Ключові рішення етапу

* **Бібліотека графіків — Chart.js + `ng2-charts`.** Легша й гнучша замість ngx-charts, простіше налаштувати темну тему й адаптивність, ще використовується в Angular-проектах. ngx-charts залишаємо як альтернативу, якщо знадобиться нативна Angular-темна тема «з коробки».
* **Чарти читають із read models Stage 22.** Нові ендпоінти аналітики повертають дані з `analytics."OrderReadModels"` / `analytics."StockLevelReadModels"`, без крос-контекстних join-ів у запиті. Це цілком відповідає межі Stage 22.
* **Темна тема за замовчуванням.** Колірова палітра графіків повинна добре виглядати і у світлій, і у темній темі (використовуємо CSS змінні Tailwind для текстів/рамок, а кольори графіків підбираємо з урахуванням обох тем).
* **Українські тексти, доступи.** Лейбли, підписи осей, тултипи — українською. Читання дашборду — усі автентифіковані (як поточний `GET /api/analytics/summary`); розширені analytic-ендпоінти — `Admin`/`Manager`.
* **Stage 24 не додає нових бізнес-метрик.** Графіки використовують існуючі суми/статуси/дати замовлень і залишків. Складні когортні аналізи, LTV-графіки, прогнози — Stage 25+.

---

## 🏗 Крок 1. Бібліотека графіків та інфраструктура фронтенду

* [x] Встановити пакети:
  ```bash
  npm install chart.js ng2-charts
  ```
  Встановлено `chart.js@^4.6.2` і `ng2-charts@^10.0.0` (v10 — остання гілка з peer
  `@angular/core >=21`; v11 вимагає Angular 22). `@types/chart.js` **не** ставимо: пакет
  deprecated, бо `chart.js` постачає власні типи.
* [x] Створити shared-компонент `UiChart` (`erp-frontend/src/app/shared/components/ui-chart/ui-chart.ts` + `.html` + `.css`):
  * обгортка над `BaseChartDirective` з `ng2-charts`;
  * приймає `type`, `data`, `options`, `height?`, `loading?`, `error?`, `emptyMessage?`, `id?`;
  * тему бере з `ThemeService` (signal `theme()`), а не з `classList`, тож перемикання теми
    перефарбовує графік без перезавантаження;
  * має стани: скелетон (`erp-skeleton`), інлайн-помилка (`erp-alert--error`), порожній стан
    (`.erp-chart-empty`) і сам `canvas`, коли є дані;
  * дефолтні `options` (вісь, сітка, легенда, тултип) зливаються з переданими через
    `mergeChartOptions`, а колір серії застосовується лише якщо датасет його не задав.
* [x] Створити утиліти кольорів у `erp-frontend/src/app/core/utils/chart-colors.ts`:
  * палітри `line`/`bar`/`pie` + кольори тексту, сітки й тултипа для світлої/темної теми;
  * `getChartColors(isDark: boolean)`, `chartColorAt(palette, index)` і `withAlpha(hex, alpha)`
    для заливки ліній.
* [x] `provideCharts(withDefaultRegisterables())` реєструється **у провайдерах `Dashboard`**,
  а маршрут `/dashboard` став `loadComponent`, щоб Chart.js потрапив у лінивий чанк
  (`dashboard` ≈ 179 kB raw / 54 kB transfer) і не роздував initial bundle понад 500 kB.
* [x] Перевірити, що `ng build` проходить після додавання залежностей: build успішний, без
  budget-попереджень; `ng test` — 426/426 (додано 6 спеків `UiChart`).

---

## 🔎 Крок 2. Бекенд: ендпоінти аналітики для графіків

* [x] У `ERP.Modules.Analytics` додати DTO — `DTOs/SalesDynamicsDto.cs` і `DTOs/OrdersByWarehouseDto.cs`.
  Полів рівно за планом (`period`, `ordersCount`, `revenue`; `warehouseId`, `warehouseName`,
  `orderCount`, `revenue`).
* [x] `TopItemDto` / `GET /api/analytics/top-items` **не** реалізовано: Stage 22 не створив
  `OrderLineReadModel`, а план дозволяє пропустити цей опціональний крок. Повертатися до нього
  можна лише разом із новою read-model-проєкцією ліній замовлення.
* [x] Додати query-handlers (MediatR, як у Stage 22):
  * `GetSalesDynamicsQuery` (`from`, `to`, `groupBy = day|month`) → групує `OrderReadModels`
    за роком/місяцем/днем (або роком/місяцем), рахує кількість замовлень і суму `TotalAmount`;
  * `GetOrdersByWarehouseQuery` (`from`, `to`) → групує за `WarehouseId`/`WarehouseName`,
    сортує за кількістю замовлень спадно;
  * спільний `Queries/AnalyticsPeriod.cs` нормалізує межі в UTC, типово бере поточний
    місяць UTC і розширює «голу» дату `to` до кінця дня (інакше `to=сьогодні` відкидало б
    сьогоднішні замовлення); `to < from` → `InvalidOperationException` (HTTP 400).
* [x] Контролер `AnalyticsController`:
  * `GET /api/analytics/sales-dynamics?from=&to=&groupBy=day` — `[Authorize]` (на класі);
  * `GET /api/analytics/orders-by-warehouse?from=&to=` — `[Authorize]`.
* [x] Дати нормалізовано в UTC; `groupBy` валідується (`day`/`month`, без урахування регістру;
  невідоме значення → 400 з українським `detail`). Скасовані замовлення (`Cancelled`)
  виключені з обох графіків: вони не дають виручки, як і в KPI `summary`.
* [x] Всі запити — `AsNoTracking`, агрегація та сортування транслюються в SQL; у пам'яті
  формується лише підпис бакета (`yyyy-MM-dd` / `yyyy-MM`), бо конкатенація рядків у
  `GroupBy` не транслюється.

---

## 🎨 Крок 3. Frontend: моделі і сервіс дашборду

* [x] `erp-frontend/src/app/features/dashboard/models/dashboard.models.ts`: додано
  * `SalesDynamicsPoint` (`period`, `ordersCount`, `revenue`; `period` — `yyyy-MM-dd` для
    денних бакетів і `yyyy-MM` для місячних);
  * `OrdersByWarehouse` (`warehouseId`, `warehouseName`, `orderCount`, `revenue`);
  * `ChartPeriod` (`day` | `month` | `all`); `all` — суто UI-значення діапазону, у `groupBy`
    ніколи не потрапляє;
  * `TopItem` **не** додано: відповідного ендпоінта немає (див. Крок 2).
* [x] `erp-frontend/src/app/features/dashboard/services/analytics.ts`: додано
  * `getSalesDynamics(from?, to?, groupBy?: 'day' | 'month')` → `GET analytics/sales-dynamics`;
  * `getOrdersByWarehouse(from?, to?)` → `GET analytics/orders-by-warehouse`;
  * межі — ISO-рядки; порожні значення `ApiService.get` відкидає, тож без параметрів
    бекенд бере поточний місяць UTC.
* [ ] Використовувати `formatCurrency` (Stage 19) для підписів значень у тултипах/лейблах;
  `formatNumber` для кількостей. Уточнення: у проєкті немає `formatNumber` — кількості
  форматує `formatQuantity`, суми — `formatMoney` (UAH) або `formatCurrency(value, currency)`.
  Застосовується у Кроці 4 разом із самими графіками, тому пункт лишається відкритим.

---

## 📊 Крок 4. Компоненти графіків на сторінці дашборду

* [x] `SalesDynamicsChartComponent` (`erp-frontend/src/app/features/dashboard/components/sales-dynamics-chart/`):
  * лінійний графік виручки по днях або місяцях (дані — `revenue`), тултип показує
    `formatMoney(revenue)` і `formatQuantity(ordersCount)`;
  * перемикання групи `day`/`month` через `select-sales-grouping`; компонент презентаційний
    і лише емітить `groupingChange`, дані вантажить дашборд;
  * заголовок «Динаміка продажів» українською; підписи бакетів форматуються в UTC
    (`dd.MM` / `MMM yyyy`), щоб не з'їжджати на день на захід від Гринвіча.
* [x] `OrdersByWarehouseChartComponent` (`erp-frontend/src/app/features/dashboard/components/orders-by-warehouse-chart/`):
  * `doughnut` частоти замовлень по складах (`cutout: 55%`), тултип — кількість і виручка;
  * заголовок «Замовлення по складах» українською.
* [x] Додати обидва компоненти на сторінку дашборду (`dashboard.html`) під KPI-картками в
  сітці `grid grid-cols-1 md:grid-cols-2 gap-6`, кожен у `erp-card` (два графіки, тому
  дво- а не триколонкова сітка); темна тема успадковується з `UiChart`.
* [x] Селектор періоду `select-dashboard-range`: «Поточний місяць», «Останні 3 місяці»,
  «Останні 6 місяців» (типово), «Останній рік». Вікно — з 1-го числа найранішого місяця
  до `now` у UTC; для одного місяця типове групування `day`, для довших — `month`.
* [x] Скелетони/порожні стани і інлайн-помилки для кожного графіка (`UiChart`): обидва
  запити незалежні, тож помилка одного не блокує ні інший графік, ні KPI-картки.

---

## 🌙 Крок 5. Темна тема та адаптивність

* [ ] Налаштувати кольори графіків для світлої/темної теми (лінії, заповнення, сегменти кругової діаграми, текст осей, сітка);
* [ ] Адаптивна висота графіків (`height` через CSS, не перекриває контент на мобільних);
* [ ] Перевірити, що графіки виглядають консистентно з `UiTable` та іншими компонентами в обох темах;
* [ ] Додати перемикання теми графіків при зміні системної/користувацької теми (якщо проєкт має такий перемикач).

---

## 🗺 Крок 6. Маршрутизація та навігація

* [ ] Дашборд вже має маршрут (головна сторінка); нових маршрутів додавати не потрібно.
* [ ] У сайдбарі (як є) підсвічувати «Дашборд» активним; графіки — частина головної сторінки, а не окрема сторінка «Аналітика».
* [ ] Якщо команда вирішить винести графіки на окрему сторінку `/analytics`, додати lazy-маршрут у `app.routes.ts` (опціонально).

---

## 🧪 План тестів

### Backend
* [x] `AnalyticsSalesDynamicsTests` (6): формат `period`/`ordersCount`/`revenue`, `groupBy=day`
  і `groupBy=month`, типове групування = `day`, `to`-дата включає весь день, порожній
  результат (вікно 1970), `groupBy=week` → 400, анонім → 401. Скасовані замовлення не
  потрапляють у суму/кількість.
* [x] `AnalyticsOrdersByWarehouseTests` (5): формат `warehouseId`/`warehouseName`/`orderCount`/
  `revenue`, групування по складах (склад без замовлень відсутній у відповіді), сортування
  за `orderCount` спадно, порожній результат, `from > to` → 400, анонім → 401.
* [x] `AnalyticsTopItemsTests` — не потрібні, ендпоінт не реалізовано (немає `OrderLineReadModel`).
* [x] Усі тести — в колекції `integration`, дельта-підхід, унікальні префікси (`WH-chart-`,
  `WH-byw-`), без абсолютних COUNT.

### Frontend
* [x] Спеки на `UiChart` (6): порожній стан, кастомне повідомлення, скелетон, інлайн-помилка,
  різниця палітр світлої/темної теми, `withAlpha` лише для hex.
* [x] Спеки на `SalesDynamicsChart` (7) і `OrdersByWarehouseChart` (6): рендер заголовків,
  порожній стан, скелетон, інлайн-помилка, формування даних/підписів (UTC), тултипи,
  емісія `groupingChange`.
* [x] Існуючі dashboard спеки проходять без змін (`ng test` — 447/447): додано перевірки
  типового вікна, перемикання діапазону, незалежності завантаження графіків і обох
  порожніх станів.
* [ ] `ng test`, `ng build` — чисто; перевірити темну тему.

---

## 📚 Документація та фінальна верифікація

* [ ] Оновити `README.md`: Stages 1–24, нові ендпоінти `analytics/sales-dynamics`, `analytics/orders-by-warehouse` (і `top-items`), бібліотека графіків, темна тема.
* [ ] Оновити `ERP.API.http`: приклади `GET /api/analytics/sales-dynamics?from=&to=&groupBy=day`, `GET /api/analytics/orders-by-warehouse`, `GET /api/analytics/top-items`.
* [ ] Зафіксувати, що Stage 24 залежить від Stage 22 (read models) і Stage 23 (надійність подій), але не вводить власних бізнес-правил.
* [ ] Ручний E2E:
  1. Відкрити дашборд → KPI-картки + дві діаграми завантажуються без помилок;
  2. Перемкнути темну тему → графіки коректно відображаються;
  3. Перемкнути період (day/month) → дані оновлюються;
  4. Перевірити мобільну ширину → графіки не ламають верстку.
* [ ] `dotnet test`, `ng test`, `ng build` — зелені; зафіксувати фактичний baseline після Stage 23.

---

## 🚫 Поза межами Stage 24

* Реaltime оновлення графіків (WebSocket/SignalR) — Stage 25+.
* Експорт графіків/звітів у PDF/PNG/Excel — функціональне розширення (File Generation, пізніші етапи).
* Когортний аналіз, LTV-графіки, CRM-аналітика — Stage 25+ (залежить від Stage 21).
* Прогнози/ML, автоматичні сповіщення про аномалії.
* Окрема сторінка «Аналітика» з багатьма графіками (наразі лише головний дашборд).
* Редагування графіків користувачем (кастомні зрізи, власні формули).

---

## ✅ Критерії готовності

* [ ] `chart.js` + `ng2-charts` встановлені, `ng build` проходить чисто.
* [ ] Створено shared-компонент `UiChart` з підтримкою світлої/темної теми.
* [ ] Ендпоінти `GET /api/analytics/sales-dynamics` і `GET /api/analytics/orders-by-warehouse` працюють, читають лише з `AnalyticsDbContext` (read models Stage 22), крос-контекстних join-ів у запиті немає.
* [ ] На дашборді є лінійний графік динаміки продажів і кругова діаграма замовлень по складах, українські лейбли, скелетони/порожні стани.
* [ ] Графіки коректно виглядають у світлій і темній темі, адаптивні на мобільних.
* [ ] Усі backend і frontend тести зелені; `dotnet test`, `ng test`, `ng build` проходять.
* [ ] `README.md` і `ERP.API.http` оновлено.
