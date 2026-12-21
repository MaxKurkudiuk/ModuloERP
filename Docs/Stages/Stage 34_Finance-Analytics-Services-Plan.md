# 📋 План: Finance, Analytics та Core/Identity як окремі сервіси (Stage 34)

Завершуємо розділення бізнес-контекстів: **Finance** (інвойси, транзакції, курси НБУ), **Analytics** (read models, KPI) і **Core/Identity** (користувачі, ролі, каталог, видача JWT) стають самостійними сервісами з власними БД. Після цього етапу моноліт `ERP.API` не володіє жодними бізнес-даними — лишається лише інфраструктурний хост, який виводиться з експлуатації в Stage 38.

> **Стан на старт (після Stage 33):** Inventory і Sales — окремі сервіси з власними БД; оплата/сторно інвойсу синхронізують `PaymentStatus` через події; сага оформлення замовлення працює. Finance, Analytics і Core досі в моноліті: `FinanceDbContext` (схема `finance`), `AnalyticsDbContext` (`analytics`), `CoreDbContext` (`core`), `AuthController`/`ProfileController`/`ItemsController`, `JwtTokenService`, `CatalogService`, NBU-клієнт.

---

## 🧭 Ключові рішення етапу

* **Finance — джерело істини грошей.** Інвойси, транзакції, курси. `PaymentStatus` у Sales — лише проєкція подій Finance.
* **Інвойс створюється з події, а не з прямого виклику.** `OrderCommittedIntegrationEvent` → `InvoiceService` створює `Issued`-інвойс; унікальність `Invoices.OrderId` гарантує ідемпотентність.
* **Курси НБУ — ідемпотентний upsert.** Один курс на `(CurrencyCode, EffectiveDate, Source)`; повторне оновлення перезаписує `Rate`/`FetchedAt`, а не створює дубль (унікальний індекс зі Stage 19 зберігається).
* **Analytics — похідна від подій.** Жодних запитів у чужі БД. Проєкції можна повністю перебудувати з журналу подій (`rebuild`), і це перевіряється тестом.
* **Core/Identity — останній, бо від нього залежать усі.** JWT-видача лишається централізованою; gateway і сервіси валідовують токени (спільний секрет у dev, JWKS у K8s).
* **Зовнішні API не змінюються.** `/api/auth/*`, `/api/profile/*`, `/api/items/*`, `/api/finance/*`, `/api/analytics/*` лишаються тими самими за префіксом і контрактом.
* **Українські тексти, доступи, світла тема.** Ролі (`Admin`/`Manager`/`WarehouseWorker`) і повідомлення зберігаються; будь-які нові екранні елементи — за `AGENTS.md`.

---

## 💵 Крок 1. `ERP.Services.Finance`

* [ ] Створити web-проєкт `ERP.Services.Finance`; посилання: `ERP.Modules.Finance`, `ERP.Contracts`, `ERP.Messaging`.
* [ ] `FinanceDbContext` → `Database=erp_finance`, `HasDefaultSchema("finance")`; перенести `finance`-схему:
  ```bash
  pg_dump --schema=finance modulo_erp_db | psql erp_finance
  ```
* [ ] Перенести контролери/сервіси: `InvoicesController` (частково в `FinanceController`), `RatesController`, `FinanceController` (transactions/summary), `InvoiceService`, `CurrencyRateService`, `NbuRateService`, валідатори.
* [ ] `OrderCommittedConsumer`: створює інвойс (`Issued`, номер `INV-{yyyy}-{orderId:D6}`), позиції зі снапшотом цін; повторна подія — no-op.
* [ ] `OrderCancelledConsumer`: не сторнує інвойс автоматично (правило з попереднього рефакторингу); лише позначає `CancellationRequested` для ручного рішення, якщо це потрібно бізнесу.
* [ ] `RefundRequestedConsumer` (від Sales): створює `Refund`-транзакцію + публікує `RefundCompletedIntegrationEvent`.
* [ ] Публікувати `InvoiceIssuedIntegrationEvent`, `InvoicePaidIntegrationEvent`, `InvoiceVoidedIntegrationEvent`, `FinancialTransactionRecordedIntegrationEvent` (для Analytics).
* [ ] `PATCH /api/finance/invoices/{id}/status`: валідація переходів (`Issued → Paid | Void`), публікація події; відповідь `200` з інвойсом.
* [ ] Ручні транзакції (`POST /api/finance/transactions`) — без змін; `SourceKey`-унікальність зберігається.

---

## 💱 Крок 2. Курси НБУ у Finance-сервісі

* [ ] Перенести `NbuRateService` і `CurrencyRateService`; додати `HttpClient` + resilience (`Microsoft.Extensions.Http.Resilience`/Polly): timeout 10 с, retry 3 з exponential, circuit breaker.
* [ ] `RatesRefreshWorker : BackgroundService`:
  * щоденне оновлення (налаштовуваний час, `Rates:RefreshHour`), плюс ручний запуск `POST /api/finance/rates/refresh`;
  * для кожної валюти — `GetRateAsync`, потім **upsert** за `(CurrencyCode, EffectiveDate, Source)`:
    ```csharp
    var existing = await db.CurrencyRates.FirstOrDefaultAsync(r =>
        r.CurrencyCode == code && r.EffectiveDate == day && r.Source == "NBU", ct);
    if (existing is null) db.CurrencyRates.Add(new CurrencyRate { ... });
    else { existing.Rate = rate; existing.FetchedAt = DateTime.UtcNow; }
    ```
  * не створює дублів при повторному запуску за ту саму дату; `FetchedAt` оновлюється (колонка «Отримано» в UI).
* [ ] Якщо НБУ не має курсу на дату (вихідний) — не створювати рядок, логувати українською, повертати порожній результат без 500.
* [ ] Тест ідемпотентності: два послідовні `refresh` за одну дату → один рядок, оновлений `FetchedAt`, однаковий `Rate`.

---

## 📊 Крок 3. `ERP.Services.Analytics`

* [ ] Створити web-проєкт `ERP.Services.Analytics`; посилання: `ERP.Modules.Analytics` (read models), `ERP.Contracts`, `ERP.Messaging`; **без** посилань на Inventory/Sales/Finance/Core.
* [ ] `AnalyticsDbContext` → `Database=erp_analytics`; перенести проєкції та `ProjectionCheckpoints`.
* [ ] Усі проєкції — лише з подій:
  * `ItemChangedIntegrationEvent` → `ItemReadModels`;
  * `StockLevelChangedIntegrationEvent` / `StockMovementRecordedIntegrationEvent` → `StockLevelReadModels` / `StockMovementReadModels`;
  * `OrderSubmittedIntegrationEvent` / `OrderCommittedIntegrationEvent` / `OrderStatusChangedIntegrationEvent` / `OrderCancelledIntegrationEvent` → `OrderReadModels`;
  * `InvoiceIssuedIntegrationEvent` / `InvoicePaidIntegrationEvent` / `FinancialTransactionRecordedIntegrationEvent` → фінансові проєкції (якщо додані).
* [ ] `GET /api/analytics/summary`, `GET /api/analytics/low-stock` — без змін контракту; дані лише з `erp_analytics`.
* [ ] `POST /api/analytics/rebuild` (лише `Admin`): повний перерахунок з журналу подій; idle-безпечний, з прогресом і блокуванням паралельних запусків.
* [ ] Реалізувати replay: `ProjectionCheckpoint` за `MessageId`/`OccurredAt`; повторне застосування події — no-op.
* [ ] Перевірити узгодженість: KPI до/після міграції збігаються (порівняння з монолітом на однакових даних).

---

## 🔐 Крок 4. `ERP.Services.Core` (Identity + Catalog)

* [ ] Створити web-проєкт `ERP.Services.Core`; посилання: `ERP.Core` (на перехідний період), `ERP.Contracts`, `ERP.Messaging`.
* [ ] `CoreDbContext` → `Database=erp_core`; перенести `Users`, `Items` + міграції; дані — `pg_dump --schema=core`.
* [ ] Перенести `AuthController` (`register`, `login`), `ProfileController`, `ItemsController`, `JwtTokenService`, `CatalogService`, валідатори.
* [ ] Зберегти поведінку:
  * реєстрація → `PendingApproval`, `202` без токена; логін заблокований `403` до активації;
  * зміна email вимагає поточного пароля; BCrypt; JWT-claims (`sub`, `email`, `name`, `role`).
* [ ] Публікувати `CustomerRegisteredIntegrationEvent`, `UserActivatedIntegrationEvent`, `ItemChangedIntegrationEvent` (name/code/price) — для Inventory/Sales/Analytics/CRM.
* [ ] JWKS: `GET /api/auth/jwks` (або `.well-known/jwks.json`) з публічним ключем; у dev — спільний HMAC-секрет через env.
* [ ] Gateway і всі сервіси валідовують `iss`/`aud`; `Audience` — `ModuloERP.Angular` для фронтенду, `ModuloERP.Internal` для service-to-service (окремий клієнт).
* [ ] `AuditLog`-події (Stage 12) публікуються в шину; централізований audit-сервіс — опційно в Stage 37.

---

## 🔀 Крок 5. Cutover кожного сервісу

* [ ] Порядок: **Finance → Analytics → Core** (Core останнім, бо від нього залежить логін).
* [ ] Для кожного:
  1. підняти сервіс на окремому порту (5301/5401/5501);
  2. паритетні тести (однакові запити/відповіді);
  3. увімкнути маршрут gateway (`/api/v1/finance/*`, `/api/v1/analytics/*`, `/api/v1/auth|profile|items/*`);
  4. спостерігати 5xx/latency/черги;
  5. вимкнути відповідні контролери в монолозі.
* [ ] Прапорці відкату для кожного маршруту; для Core — окремий аварійний режим (моноліт ще видає токени, доки всі не перейдуть).
* [ ] JWT-секрет має бути ідентичним у монолозі та Core під час перехідного періоду; після cutover — ротація.
* [ ] Оновити `Api-Route-Ownership.md`: усі маршрути → сервіси, моноліт — лише fallback.

---

## 🧪 План тестів

* [ ] `FinanceInvoiceTests`: `OrderCommitted` → один інвойс (повтор → no-op); оплата → `InvoicePaid`; сторно → `InvoiceVoided`; суми/валюти/курс збігаються з монолітом.
* [ ] `RatesIdempotencyTests`: повторний refresh за ту саму дату → один рядок, оновлений `FetchedAt`; різні джерела (`NBU` vs `Manual`) не конфліктують; відсутній курс → без 500.
* [ ] `FinanceRefundTests`: `RefundRequested` → `Refund`-транзакція + `RefundCompleted`; повтор не дублює.
* [ ] `AnalyticsProjectionTests`: проєкції будуються з подій; rebuild дає ідентичні KPI; повторна подія — no-op; low-stock коректний.
* [ ] `CoreAuthTests`: реєстрація/активація/логін, `PendingApproval` → `403`, зміна email з паролем, JWKS валідний, ролі в токені.
* [ ] `CatalogEventTests`: створення/оновлення товару → `ItemChangedIntegrationEvent`; Inventory/Sales проєкції оновлюються.
* [ ] `MigrationParityTests`: кількості/суми `finance`, `analytics`, `core` до/після копіювання.
* [ ] E2E через gateway: логін → створення замовлення → інвойс → оплата → dashboard KPI → курси НБУ.

---

## 📚 Документація та фінальна верифікація

* [ ] Оновити `README.md`: повна карта сервісів і БД, JWKS, прапорці cutover, як запустити всі процеси.
* [ ] Оновити `ERP.API.http`: усі маршрути через gateway, приклади авторизації, курси, аналітика.
* [ ] ADR `Docs/ADR/0008-finance-service.md`, `0009-analytics-read-models.md`, `0010-core-identity.md`.
* [ ] Оновити `ARCHITECTURE.md`: повна карта сервісів і БД (Finance, Analytics, Core/Identity), авторизація через JWKS, моноліт як fallback; схема «System at a glance» — цільовий стан.
* [ ] Ручний E2E:
  1. зареєструватися → адмін активує → логін через Core-сервіс;
  2. створити замовлення → інвойс у Finance; оплатити → `PaymentStatus` у Sales;
  3. `refresh` курсів НБУ двічі за одну дату → один рядок;
  4. dashboard показує KPI з Analytics; rebuild не ламає цифри.
* [ ] `dotnet test`, `ng test`, `ng build` — зелені.

---

## 🚫 Поза межами Stage 34

* Kubernetes і Helm — Stage 36.
* Видалення моноліту — Stage 38.
* Повноцінний BI/звіти та інтерактивні графіки (Stage 24) — окремий функціонал.
* Зовнішній identity provider (Keycloak/Auth0) — JWT лишається власним.
* Мультивалютна переоцінка залишків і складський облік у валюті — бізнес-розширення.

---

## ✅ Критерії готовності

* [ ] Finance, Analytics і Core працюють як окремі сервіси з БД `erp_finance`, `erp_analytics`, `erp_core`.
* [ ] Інвойси створюються з подій; оплата/сторно публікують події; повторна доставка не дублює.
* [ ] Курси НБУ оновлюються ідемпотентно (один рядок на валюту/дату/джерело, `FetchedAt` оновлюється).
* [ ] Analytics рахує KPI лише з проєкцій; rebuild і replay працюють.
* [ ] Логін/реєстрація/профіль/каталог працюють через Core; JWKS доступний; ролі збережені.
* [ ] Усі маршрути gateway ведуть у сервіси; моноліт — лише fallback; є прапорці відкату.
* [ ] Усі тести (включно з паритетом даних) зелені; README/ADR оновлені.
