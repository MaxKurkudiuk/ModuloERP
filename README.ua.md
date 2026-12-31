# ModuloERP

[English](README.md) | [Українська](README.ua.md)

Модульний моноліт ERP-системи, побудований на **.NET + PostgreSQL** (бекенд) і **Angular + Tailwind CSS** (фронтенд).

> **Статус:** Етапи 1–31 з `Docs/Stages` реалізовано (фундамент бекенду, Core БД, JWT-автентифікація, Angular-оболонка + спільний UI-шар, бекенд і фронтенд Inventory, Auth UI, бекенд і фронтенд Sales, події MediatR, тестування/аудит, рефакторинг складу, каталог продуктів, журнал руху запасів, аналітика дашборда, профіль користувача + налаштування теми, редагування профілю + реєстрація з підтвердженням, модуль Finance з автоматичним виставленням рахунків, облік доходів/витрат, чистий прибуток і мультивалютні курси НБУ, модуль Purchasing з постачальниками, прайс-листами, замовленнями на закупівлю, надходженнями на склад і правилами автоматичного поповнення, модуль CRM з клієнтами, взаємодіями, рівнями/балами лояльності, правилами знижок, RFM-метриками та інтеграцією в оформлення продажу, CQRS read-моделі у схемі `analytics` з проєкціями, що оновлюються подіями, операції rebuild/reconcile/status і задокументованою eventual consistency, транзакційний outbox у `core` з атомарно зафіксованими повідомленнями, polling-публікатор MediatR, ідемпотентні споживачі та Admin-ендпоінти черги, інтерактивні графіки з підтримкою теми (Chart.js + ng2-charts) на дашборді, Admin-область UI для керування користувачами (`/admin/users`: активація, блокування, зміна ролей), моніторингу outbox (`/admin/outbox`: лічильники, перегляд payload, retry/process-now/cleanup) і моніторингу черг RabbitMQ (`/admin/messaging`: глибина черг через Management API, DLQ peek/replay/discard), UX створення замовлення в Sales з автодоповненням продуктів і чернетками в Local Storage, генерація PDF-рахунків (QuestPDF) та експорт руху товарів у .xlsx/.csv (EPPlus) з кнопками завантаження на фронтенді, інтеграція з перевізниками Nova Poshta / Ukrposhta (створення ТТН, синхронізація трекінгу, дзеркало доставки в замовленні) і фіскалізація ПРРО (чеки Checkbox / Вчасно.Каса, що виписуються на зафіксованому переході в `Paid`) зі сторінками `/delivery` і `/fiscal` на фронтенді; Етап 29 додає ендпоінти `/health*` (Admin/Manager), анонімний `/metrics` (prometheus-net), контейнеризовані `erp_api` + `erp_frontend` (nginx same-origin-прокси, runtime-ін'єкція `config.js`), стек моніторингу Prometheus + Grafana + postgres_exporter із provisioning-дашбордом «ERP Monitoring» і CI-workflow GitHub Actions — бекенд за замовчуванням працює in-process (`Messaging:Mode=InProcess`); брокер RabbitMQ Stage 30 уже в dev-стеку, а Admin-ендпоінти черг/DLQ працюють з ним; повне перемикання потоку подій заплановане на Етапи 30–38; Етап 31 розв'язав межі модулів — нуль міжмодульних посилань (контролюється `ERP.ArchitectureTests`), міжмодульні читання через in-process read-контракти, міжмодульні факти через integration-події (ADR 0003/0004), API версіоновано під `/api/v1/...` з `X-Correlation-Id` у кожній відповіді (Крок 6); Етап 32 (YARP-шлюз + винесений Inventory-сервіс в окремій БД `erp_inventory`) реалізовано до Кроку 5 (перемикання трафіку) на гілці етапу — закриття етапу чекає на фінальний docs-блок і ручний E2E-чекліст).

## Технологічний стек

| Шар | Технологія |
|---|---|
| Бекенд | .NET 10 Web API (`ERP.API`) |
| ORM / міграції | EF Core 10 + `Npgsql.EntityFrameworkCore.PostgreSQL` 10 |
| База даних | PostgreSQL 17 (Docker, `postgres:17-alpine`) |
| Автентифікація | JWT Bearer (`Microsoft.AspNetCore.Authentication.JwtBearer` 10), BCrypt (`BCrypt.Net-Next` 4.2) |
| Валідація | FluentValidation 12 (кожен модуль, реєстрація за збіркою) |
| Документація API | Swagger (Swashbuckle, підтримка JWT Bearer) |
| Фронтенд | Angular 21 (standalone-компоненти, роутинг, OnPush + signals, `inject()`), TypeScript 5.9 |
| Графіки | Chart.js 4 + ng2-charts 10 через спільний `UiChart` з підтримкою теми (Етап 24) |
| Файлова генерація | QuestPDF (Community-ліцензія) для PDF-рахунку; EPPlus (некомерційна ліцензія) для експорту руху товарів у .xlsx/.csv (Етап 27) |
| Зовнішні інтеграції | Типізовані `HttpClient`-клієнти для Nova Poshta / Ukrposhta (ТТН + трекінг) і Checkbox / Вчасно.Каса (чеки ПРРО), застаблені loopback-серверами `HttpListener` у тестах (Етап 28) |
| Стилізація | Tailwind CSS v4 (CSS-first, `@import "tailwindcss"`, `@tailwindcss/postcss`) + темна тема на основі класу (`.dark` на `<html>`, зберігається в Local Storage) |
| Тести фронтенду | Vitest через `ng test` (поруч розташовані `*.spec.ts`, 627 тестів проходять на Етапі 28) |
| Тести бекенду | `ERP.IntegrationTests` — HTTP-тести на спільному Testcontainers PostgreSQL (344 тести проходять на Етапі 28) |

## Архітектура

Модульний моноліт. `ERP.API` — це хост; бізнес-логіка живе в бібліотеках класів модулів, які посилаються лише на `ERP.Core` та `ERP.Contracts` — із Stage 31 Крок 4 жоден модуль не посилається на інший (читання між модулями — через in-process read-контракти, побічні ефекти — через інтеграційні події). Із Stage 31 Крок 5 границі enforce-яться `ERP.ArchitectureTests` (швидкі metadata-only правила, fail-fast крок у CI): новий міжмодульний виклик — лише через `ERP.Contracts` + шину або HTTP-клієнт, ніколи через `ProjectReference` на сусідній модуль:

```text
ModuloERP/
├── ERP.API/                 # Хост: Program.cs, DI-розширення, контролери, middleware
│   ├── Controllers/         # Auth, Warehouses, Stocks (adjust/transfer/movements + export, Етап 27), Orders (+ PATCH status), Items, Analytics, ReadModels (analytics rebuild/reconcile/status), Outboxes (Admin outbox list/status/retry/process-now/cleanup), Users (Admin list/activate/block/unblock/role, Stage 25), Profile, Finance (invoices/transactions/rates + invoice PDF), Fiscal (Admin receipts list/details/reissue, Stage 28), Delivery (shipments/sync/providers, Stage 28), Purchasing (suppliers/orders/reorder), CRM (customers/interactions/loyalty/discount-rules)
│   ├── Extensions/          # DbContextExtension, IdentityExtension, CoreExtension (outbox options/processor/admin), InventoryExtension, SalesExtension, CatalogExtension, AnalyticsExtension, FinanceExtension, DeliveryExtension (типільзовані клієнти перевізників + опції, Stage 28), PurchasingExtension, CrmExtension, MediatR extension
│   └── Middleware/          # ExceptionHandlingMiddleware (InsufficientStockException → 409, InvalidOrderStatusTransitionException → 409, DuplicateResourceException → 409, OperationInProgressException → 409, DeliveryApiException → 502, KeyNotFoundException → 404, InvalidOperationException → 400), ApiVersioningMiddleware (/api/* → /api/v1/* rewrite before routing, Stage 31 Крок 6), CorrelationIdMiddleware (X-Correlation-Id accept/generate/echo, Stage 31 Крок 6)
├── ERP.Gateway/             # YARP reverse-proxy (Stage 32 Крок 1): точка входу фронтенду — host dev 7001/5001, compose cutover-вхід 127.0.0.1:5010 (Крок 5) — маршрутизація/JWT/CORS/rate-limit/correlation/health/metrics; без DbContext/бізнес-логіки (GatewayBoundaryTests)
├── ERP.Services.Inventory/  # Винесений Inventory-сервіс (Stage 32 Крок 2): bare-маршрути /api/warehouses + /api/stocks, власні read-запити StockReadService, HttpCatalogReader, MassTransit bus outbox на InventoryDbContext; host dev 5101, compose-internal 8080 + опубліковано на 127.0.0.1:5101 для прямого зондування (Крок 5)
├── ERP.Core/                # CoreDbContext (schema: core), User (+ FirstName/LastName, Status), CoreItem, OutboxMessage + IOutbox/Outbox/OutboxProcessor, JWT service, Auth + Profile + admin user DTOs (PagedResult, UserAdminDtos), UserAdminService, CatalogService, CoreCatalogReader (in-process ICatalogReader, Stage 31 Крок 4), events (OrderCreated, OrderCommitted, OrderCancelled, OrderCancelledCommitted, OrderStatusChangedCommitted, PurchaseOrderReceived, ItemChanged, WarehouseChanged, StockLevelChanged, StockMovementRecorded, ShipmentSynced, ShipmentDelivered), domain exceptions
│   └── Data/Migrations/     # Міграції InitialCore + ItemName255 + AddUserNames + AddUserStatus + RemoveUserName + AddOutboxMessages
├── ERP.Modules.Inventory/   # InventoryDbContext (schema: inventory), Warehouse, Stock, StockMovement (+ Reference), validators, service, InventoryReader (реалізація IInventoryReader — in-process read-контракт, Stage 31 Крок 4), експорт руху запасів (EPPlus, Етап 27), order + receipt event handlers
│   └── Data/Migrations/     # Міграції InitialInventory + AddStockMovements + AddStockMovementReference
├── ERP.Modules.Sales/       # SalesDbContext (schema: sales), Order/OrderItem (+ nullable WarehouseId, RefundRequired, дзеркало доставки: TrackingNumber/ShippingProviderId/ShippedAt/DeliveryCost/DeliveryStatus), DTOs, SalesService (status transitions, cancel compensation, UpdateOrderDeliveryAsync — викликається власним shipment-консьюмерами/bridge-хендлерами Sales, Stage 31 Крок 4), SalesOrderReader (реалізація IOrderReader), консьюмери ShipmentSynced/ShipmentDelivered (bus-half, Крок 4), validators
│   └── Data/Migrations/     # Міграції InitialSales + cancel-compensation + AddDeliveryFieldsToOrders
├── ERP.Modules.Delivery/    # DeliveryDbContext (schema: delivery), DeliveryProvider, Shipment (унікальний OrderId), ShipmentTracking (лише дописування), типізовані клієнти Nova Poshta / Ukrposhta, DeliveryService (створення ТТН, синхронізація трекінгу, sweep; без посилання на Sales з Stage 31 Крок 4 — читання через IOrderReader, дзеркало через посткомітні факти ShipmentSynced/ShipmentDelivered), слухач OrderStatusChangedCommitted (Stage 28)
│   └── Data/Migrations/     # Міграції InitialDelivery + AddDeliveryIntegrationFields (сіє двох перевізників)
├── ERP.Modules.Finance/     # FinanceDbContext (schema: finance), Invoice/InvoiceItem, FinancialTransaction, CurrencyRate, FiscalReceipt (ПРРО), invoice sync + NBU rate services, сервіс PDF-рахунку (QuestPDF, Етап 27), типізовані клієнти Checkbox / Вчасно.Каса + фіскальний обробник на зафіксованому переході в Paid (Stage 28), validators
│   └── Data/Migrations/     # Міграції InitialFinance + AddFiscalReceipts
├── ERP.Modules.Purchasing/  # PurchasingDbContext (schema: purchasing), Supplier/SupplierItem, PurchaseOrder/PurchaseOrderItem, ReorderRule, receipt event publisher, ReorderService + background worker, validators
│   └── Data/Migrations/     # Міграції InitialPurchasing + AddSupplierTerms + AddPurchaseOrderDetails
├── ERP.Modules.Analytics/   # AnalyticsDbContext (schema: analytics) + CQRS read-моделі, журнал-driven payload-проєкції (без залежності від Inventory/Sales), черга проєкцій/хендлери, rebuild/reconcile/status сервіси, Admin-операції (Stage 22 + Stage 31 Крок 3)
│   └── Data/Migrations/     # Міграція InitialAnalyticsReadModels
├── ERP.Modules.CRM/         # CrmDbContext (schema: crm), Customer/CustomerInteraction/CustomerOrder (+ власний enum CustomerOrderStatus), LoyaltyAccount/LoyaltyTransaction, DiscountRule, post-commit event handlers, metrics/RFM + journal-driven reconcile сервіси (Stage 31 Крок 4 — без посилання на Sales), validators (Stage 21)
│   └── Data/Migrations/     # Міграція InitialCrm
├── ERP.IntegrationTests/    # HTTP-тести на спільному Testcontainers PostgreSQL (TestFixture, твердження на основі дельт)
├── ERP.ArchitectureTests/   # Архітектурні правила над metadata збірок: межі модулів, контракти, тонкі контролери (швидко, без Docker — Stage 31 Крок 5)
├── erp-frontend/            # Angular-застосунок (src/app: core/ [ApiService, auth/theme services, guards, interceptor, error handler], shared/ [ui-*, sort, format, password validators, download], features/auth + dashboard + inventory + sales + crm + catalog + movements + profile + finance + purchasing + delivery + fiscal + admin, layout/)
├── Dockerfile               # образ контейнера ERP.API: multi-stage SDK → aspnet:10.0 (Stage 29)
├── docker-compose.yml       # Контейнери: PostgreSQL (erp_postgres_db) + erp_api + erp_gateway (Stage 32 Крок 1) + erp_inventory (Stage 32 Крок 2) + erp_frontend + моніторинг: erp_prometheus, erp_grafana, erp_postgres_exporter (Stage 29) + брокер RabbitMQ erp_rabbitmq (Stage 30)
├── .github/workflows/ci.yml # CI: build / test / docker-build на push + PR до master (Stage 29)
├── prometheus/prometheus.yml # Конфігурація збору Prometheus: /metrics erp_api / erp_gateway / erp_inventory + erp_rabbitmq (rabbitmq_prometheus, internal 15692) + postgres_exporter (Stage 29 + 32)
├── grafana/provisioning/    # Grafana: автоматичне підключення джерела даних + дашборд «ERP Monitoring» (Stage 29)
├── scripts/seed-test-users.ps1, scripts/seed-test-items.sql, scripts/verify-inventory-migration.sql (Stage 32 Крок 3), scripts/reconcile-inventory-cutover.ps1 (Stage 32 Крок 5)
├── docker/postgres/init/    # 01-databases.sql — idempotent-створення erp_inventory (Stage 32 Крок 3)
├── docker/rabbitmq/         # Dockerfile — RabbitMQ wrapper-образ з увімкненим плагином rabbitmq_prometheus (Stage 32 Крок 5)
└── Docs/                    # ERP_Development_Plan.md + Stages/ покрокові плани
```

### Потік запиту (Stage 32 — gateway + винесений Inventory-сервіс)

```text
Браузер — Angular SPA (host dev :4200 / compose nginx :4300, same-origin проксі /api)
    │  HTTPS/JSON + Bearer JWT
    ▼
ERP.Gateway (YARP) — host dev https://localhost:7001 / http://localhost:5001 · compose публічний вхід 127.0.0.1:5010
    │  JWT · CORS · rate limit · X-Correlation-Id · прапорець відкату Gateway:Routes:inventory:Enabled
    │
    ├── /api/warehouses|stocks (+ /api/v1/... перезаписується на bare-шляхи)
    │       ▼
    │   ERP.Services.Inventory — host dev http://localhost:5101 · compose erp_inventory:8080 (зондування 127.0.0.1:5101)
    │       └── БД erp_inventory (схема inventory — спільна з монолітом до Stage 33/38)
    │
    └── все інше (/api/orders, /api/auth, catch-all /api/{**})
            ▼
    ERP.API (моноліт) — host dev http://localhost:5100 · compose erp_api:8080 (internal-only)
            └── БД modulo_erp_db (core, sales, …; InventoryDbContext → erp_inventory під час переходу)

RabbitMQ — інтеграційна шина: черги erp-api-* / erp-inventory-* + DLQ <queue>_error (Messaging:Mode)
```

Шлюз — єдина точка входу із Stage 32 Крок 5; фронтенд не змінювався (той самий базовий URL `ApiService`, та сама механіка nginx). Деталі: `ARCHITECTURE.md` («API gateway and the extracted Inventory service»), ADR 0005/0006.

### Схеми бази даних (PostgreSQL, БД `modulo_erp_db`)

Ідентифікатори — **PascalCase і в лапках** (`core."Users"`), так задумано: Npgsql зводить імена без лапок до нижнього регістру, тому кожен запит бере їх у лапки. Не «виправляйте» регістр.

| Схема | Таблиці | Власник |
|---|---|---|
| `core` | `"Users"` (унікальний email, роль/статус зберігаються як рядки), `"Items"` (універсальний каталог: SKU `Code` унікальний, `Name` ≤ 255, `BasePrice` точність 10,2), `"OutboxMessages"` (транзакційний outbox: `Type` = повне ім'я CLR-події, `Payload` JSON, `ProcessedAt?`, `Retries`/`MaxRetries`, `Error?`, `OccurredAt`; індекси за `ProcessedAt` DESC + `OccurredAt`, без міжсхемних FK) | `CoreDbContext` |
| `inventory` | `"Warehouses"`, `"Stocks"` (`WarehouseId`, логічний `ItemId` → `core."Items"`, `Quantity`), `"StockMovements"` (журнал лише з дописуванням: item, дельта qty, тип Inbound/Outbound/Transfer, склад-джерело/призначення, `CreatedBy`, необов'язковий `Reference`, наприклад `PO-{id}` для надходжень за закупівлею; зв'язки зі складами `Restrict`, щоб історія переживала склади) | `InventoryDbContext` |
| `sales` | `"Orders"` (рядковий `Status`: Pending/Paid/Shipped/Cancelled, `CustomerId?` як логічне посилання на `crm."Customers"`, знімки `CustomerName`/`CustomerPhone`, `Subtotal`/`DiscountPercent`/`DiscountAmount`/`PointsRedeemed`/`PointsDiscountAmount`/`TotalAmount` numeric(10,2), `UserId`, nullable `WarehouseId`, `RefundRequired`, дзеркало доставки: `TrackingNumber?` (≤100, унікальний фільтрований індекс), `ShippingProviderId?` (звичайний int → `delivery."DeliveryProviders"`, без FK), `ShippedAt?`, `DeliveryCost` numeric(14,2), рядковий `DeliveryStatus` (None/Created/InTransit/Delivered/Exception/Cancelled)), `"OrderItems"` (історичний знімок `BasePrice`, каскадне видалення) | `SalesDbContext` |
| `finance` | `"Invoices"` (`Number` `INV-{yyyy}-{orderId:D6}`, `OrderId`, `CustomerName`, `CustomerInfo` jsonb, `Currency`, `ExchangeRate`, `Subtotal`/`TotalAmount` numeric(14,2), `Status` Issued/Paid/Void/Refunded, `IssuedAt`/`DueAt`/`PaidAt`/`CreatedAt`), `"InvoiceItems"` (ItemId, ItemCode/ItemName, Quantity, UnitPrice/LineTotal, каскад від Invoices), `"FinancialTransactions"` (`Type` Income/Expense, `Category` Sales/Rent/Salary/Purchase/Refund/Other, `Amount`/`AmountBase` numeric(14,2), `Currency`/`ExchangeRate`, `OccurredAt`, `Description`, `InvoiceId?`, унікальний `SourceKey?`, `CreatedBy`), `"CurrencyRates"` (`CurrencyCode`, `Rate` numeric(18,6), `EffectiveDate` date, унікальна пара з CurrencyCode, `Source`, `FetchedAt`), `"FiscalReceipts"` (унікальний `OrderId` як логічне посилання на `sales."Orders"`, рядкові `Provider` Checkbox/VchasnoCasa + `Status` Sent/Failed/Acknowledged, `ReceiptNumber?` (null поки Failed), `FiscalSign?`, `Amount` numeric(14,2), `ErrorMessage?` ≤2000, `SentAt`/`UpdatedAt`) | `FinanceDbContext` |
| `purchasing` | `"Suppliers"` (`Code` у верхньому регістрі, унікальний, контактні/умовні поля, `Currency`, `IsActive` як прапорець soft-delete), `"SupplierItems"` (прайс-лист для пари постачальник/товар: `UnitCost` numeric(14,2), `MinOrderQuantity`, успадкована `Currency`, `IsActive`), `"PurchaseOrders"` (`Number` `PO-{yyyy}-{id:D6}`, `Status` Draft/Ordered/Received/Cancelled, `Source` Manual/AutoReorder, id постачальника/складу, `ExpectedDeliveryDate` date, підсумки numeric(14,2), `ReceivedAt`), `"PurchaseOrderItems"` (ItemId + знімок code/name, `Quantity`, `UnitCost`, `LineTotal`, каскад від замовлень), `"ReorderRules"` (унікальна пара `WarehouseId`+`ItemId`, поріг `MinQuantity`, `TargetQuantity`, `IsActive`) | `PurchasingDbContext` |
| `crm` | `"Customers"` (`Code` `CUS-{sequence:D6}` з `crm."CustomerCodeSeq"`, ім'я/телефон/email/адреса, `Status` Active/Inactive/Blocked, метрики LTV/RFM), `"CustomerInteractions"` (таймлайн лише з дописуванням), `"CustomerOrders"` (проєкція на замовлення: сума, `Status` як у Sales, дата виручки — унікальний `OrderId`), `"LoyaltyAccounts"` (1:1 з клієнтом, баланс балів, рівень, конкурентність через `xmin`), `"LoyaltyTransactions"` (леджер лише з дописуванням, унікальна пара `(OrderId, Type)`), `"DiscountRules"` (таргетинг за рівнем/сегментом, відсоток або фіксована сума) | `CrmDbContext` |
| `delivery` | `"DeliveryProviders"` (унікальний `Code` NovaPoshta/UkrPoshta, `Name`, `ApiUrl` (конфіг може перевизначити), `ApiKey?` (конфіг — джерело істини; рядкове перевизначення), `IsActive`; сіяно двох перевізників), `"Shipments"` (унікальний `OrderId` — одна ТТН на замовлення, `ProviderId` FK Restrict у межах схеми, `ProviderShipmentId?`, `TrackingNumber?` (≤100, унікальний фільтрований індекс), рядковий `Status` Created/InTransit/Delivered/Exception/Cancelled, `Cost` numeric(14,2), `Currency` типово UAH, `LastSyncedAt?`; індекс `(Status, LastSyncedAt)` для sweep), `"ShipmentTracking"` (історія перевізника лише з дописуванням: рядковий `Status`, `StatusDescription?`/`City?`/`Warehouse?`, `OccurredAt`; каскад від Shipments) | `DeliveryDbContext` |
| `analytics` | `"ItemReadModels"` (знімок каталогу: code/name/price), `"WarehouseReadModels"` (name/location), `"StockLevelReadModels"` (унікальна пара `(WarehouseId, ItemId)`, поточна кількість + знімкові назви), `"StockMovementReadModels"` (`MovementId` = id вихідного журналу, лише дописування, type/from/to/date), `"OrderReadModels"` (status/totals/знімок клієнта), `"ProjectionCheckpoints"` (на кожну проєкцію: `LastSourceId`/`LastSourceAt`/`LastSuccessAt`/`LastError`/`IsInitialized`; для проєкції руху `LastSourceAt` водночас watermark страхувального сканування — момент останнього replay-рядка журналу — а `LastSourceId` = найвищий id руху, informational) | `AnalyticsDbContext` |

Міжмодульні посилання логічні (наприклад, `Stock.ItemId` / `StockMovement.ItemId` → `core."Items".Id`, `PurchaseOrder.SupplierId` → `purchasing."Suppliers".Id`), а не FK-обмеження — модулі залишаються слабко зв'язаними. З Stage 31 Крок 4 колишні міжмодульні LINQ read-join'и (каталожні джойни `InventoryService`, перевірки товарів/складів/залишків `PurchaseOrderService`) проходять через in-process read-контракти `ICatalogReader`/`IInventoryReader` (незмінні snapshot-DTO — `CatalogItemSnapshot`, `WarehouseSnapshot`/`StockSnapshot`, `OrderSnapshot`/`OrderLineSnapshot`; а пошук замовлення на боці Delivery використовує `IOrderReader`); запити дашборда аналітики лишаються в межах read-моделей `analytics`.

### CQRS read-моделі (`analytics`, Етап 22)

Сторона запису не змінилася: Inventory/Sales/CRM/Finance/Purchasing володіють своїми вихідними таблицями й
транзакціями. Сторону читання для дашборда, low-stock, запасів складу та
руху запасів обслуговує `AnalyticsDbContext` зі схеми `analytics`:

- **Запити** (`GET /api/analytics/*`, `GET /api/stocks/{id}`, `GET /api/stocks/movements`)
  — це обробники MediatR `IRequest` над read-моделями — жодних міжконтекстних join'ів у
  шляху запиту. Зі Stage 31 Крок 3 жоден сервіс Analytics більше не читає вихідну
  таблицю: Admin-статус показує власні counts read-моделей, чекпойнти та журнал-backlog
  доставки (через контракт `IIntegrationEventJournal`).
- **Події проєкцій** публікуються після фіксації вихідного запису:
  `ItemChangedEvent` (каталог core), `WarehouseChangedEvent` (create/update/delete),
  `StockLevelChangedEvent` (adjust/transfer; зі Stage 31 Крок 3 несе абсолютну
  кількість — `null` означає рядок журналу до Кроку 3, такий проєкцію пропускає),
  `StockMovementRecordedEvent` (активований Кроком 3 — кожен рядок журналу руху:
  adjust/transfer, надходження та post-commit каскад Inventory, який републікує
  рухи `ORDER-{orderId}`/`ORD-{orderId}`), а також
  `OrderCommittedEvent`/`OrderCancelledCommittedEvent`/`OrderStatusChangedCommittedEvent`.
  `PurchaseOrderReceivedEvent` більше не тригер Analytics — ефект прийняття приходить
  як факти StockLevelChanged/StockMovementRecorded. Обробники ідемпотентні
  (унікальні `(WarehouseId, ItemId)`, `MovementId`, `OrderId`).
- **`Analytics:ProjectionMode`** — `Background` у продакшені (обмежена in-process черга +
  hosted worker, із `Analytics:MovementPollSeconds` як страхувальним скануванням, що
  replay-ить рядки журналу `StockMovementRecorded` після watermark чекпойнта руху)
  і `Inline` в інтеграційних тестах, щоб твердження POST→GET були детермінованими.
  `Analytics:AutoBackfill=true` перебудовує неініціалізовані проєкції під час старту; на великих
  базах тримайте його `false`.
- **Eventual consistency** навмисна: читання одразу після запису може короткочасно
  повернути попередню проєкцію. POST adjust/transfer запасів повертає зафіксований
  `StockDto`, тож `StockManagement` оновлює відповідний рядок локально замість перезавантаження.
  `/api/orders` залишається на Sales (read-your-writes).
- **Відновлення** лише для Admin під `/api/analytics/read-models`. Зі Stage 31 Крок 3
  усі три операції працюють із журналом Stage 23 (через `IIntegrationEventJournal`), а
  не з вихідних схем: `GET /status` (counts read-моделей, `IsInitialized`, `LastSuccessAt`,
  `LastError`, журнал-backlog), `POST /rebuild` (replay журналу в порядку залежностей —
  orders двома disjoint-проходами: спочатку коміти, потім транзиції) і `POST /reconcile`
  (порівнює найновіший факт журналу на ключ із read-моделями, ремонтує дрейф,
  unverifiable-рядки лишає). Повна перебудова ідемпотентна; rebuild і reconcile ділять
  той самий 409-гейт.
- **Знімки**: оновлення товару освіжає поточні назви товарів у stock-level; перейменування складу оновлює
  лише `WarehouseReadModels`, тож наявні рядки stock-level і руху зберігають назву, зафіксовану
  при проєкції (пізніша проєкція запасів може підхопити нову назву). Рядки руху та
  замовлень ніколи не переписуються.

### Транзакційний outbox (`core`, Етап 23)

Посткомітні побічні ефекти доставляються через `core."OutboxMessages"` замість inline
`mediator.Publish`:

- **Атомарний запис**: `IOutbox.EnqueueAsync` серіалізує подію (`OutboxJson`, camelCase) і
  зберігає її в тій самій транзакції `CoreDbContext`, що й бізнес-зміна. Відкочений продаж
  не залишає рядка; зафіксований продаж завжди залишає один.
- **Доставка**: `OutboxProcessor` (`BackgroundService`; секція `Outbox` налаштовує
  `Enabled`, `PollIntervalSeconds`, `BatchSize`, `MaxRetries`) опитує очікуючі рядки, розв'язує
  CLR-тип з `Type`, десеріалізує payload і публікує його через MediatR у новому DI-
  скоупі. Успіх встановлює `ProcessedAt`; збій збільшує `Retries` і записує `Error` до
  `MaxRetries`. Доставка — at-least-once і переживає перезапуск API, бо очікуючі рядки
  залишаються в таблиці.
- **Що проходить через outbox**: `OrderCommittedEvent`, `OrderCancelledCommittedEvent`,
  `OrderStatusChangedCommittedEvent`, `WarehouseChangedEvent`, `StockLevelChangedEvent`,
  `ItemChangedEvent`, `PurchaseOrderReceivedEvent`. Критичні для запасів `OrderCreatedEvent` /
  `OrderCancelledEvent` залишаються транзакційними, бо їхній збій має відкотити замовлення.
- **Контракт споживача**: кожен обробник ідемпотентний (унікальний `Invoices.OrderId`,
  `CustomerOrders.OrderId`, `LoyaltyTransactions (OrderId, Type)`, ключі upsert read-моделей,
  `StockMovement.Reference = "PO-{id}"`), тож повторна доставка нічого не змінює. Заголовок
  рахунку Finance та його рядки записуються в одній транзакції.
- **Admin** (`/api/core/outbox`, лише Admin): `GET /` (з пагінацією, фільтр `processed`),
  `GET /status` (pending/failed/processed + остання публікація), `POST /{id}/retry`,
  `POST /process-now` і `DELETE /processed?olderThanDays=7`. Ендпоінт статусу read-моделей
  (`GET /api/analytics/read-models/status`) також показує чергу outbox.
- **Без брокера**: цей етап — це PostgreSQL outbox + polling + MediatR. MassTransit/RabbitMQ
  належить до міграції на мікросервіси Етапів 30–38; доставка at-least-once, а не
  exactly-once.

### Інтерактивні графіки (Етап 24)

Дашборд рендерить два графіки з агрегатів read-моделей; жодних бізнес-правил не додано і
нічого не пишеться на шляху читання:

- **Ендпоінти** (`[Authorize]`): `GET /api/analytics/sales-dynamics?from=&to=&groupBy=day|month`
  (кількість замовлень + виручка на кожен UTC-бакет дня/місяця, скасовані замовлення виключені, типово —
  поточний UTC-місяць; `to` лише з датою охоплює весь день; `to < from` → 400) і
  `GET /api/analytics/orders-by-warehouse?from=&to=` (кількість замовлень + виручка на склад,
  сортування за кількістю за спаданням; склади без замовлень пропускаються).
- **Запити** читають лише `OrderReadModels` в `AnalyticsDbContext` — жодних міжсхемних join'ів у
  шляху запиту, тож Етап 24 залежить від read-моделей Етапу 22 і гарантій доставки
  Етапу 23, але не володіє власною проєкцією.
- **Фронтенд**: `chart.js` + `ng2-charts` завантажуються з лінивим чанком `/dashboard` (початковий
  бюджет бандла не змінюється). Спільний `UiChart` володіє типовими налаштуваннями з урахуванням теми (палітри
  line/bar/pie, кольори осей/сітки/легенди/тултіпів з `core/utils/chart-colors.ts`), а також
  скелетоном завантаження, порожнім станом і inline-помилкою. `SalesDynamicsChart` — лінійний графік виручки
  з перемикачем `day`/`month`; `OrdersByWarehouseChart` — пончик кількості замовлень з
  виручкою в тултіпі. Селектор діапазону (поточний місяць / 3 / 6 / 12 місяців) обчислює
  інклюзивне UTC-вікно, і кожен графік завантажується незалежно, тож один збійний ендпоінт ніколи не залишає
  порожнім інший графік чи KPI-картки. Висота графіка — це CSS-змінна з обмеженням 240px нижче
  640px, і перемикання теми перефарбовує графіки без перезавантаження.

### Admin UI (`/admin`, Етап 25)

`/admin` — це лінива Angular-область за `adminGuard`: анонімні відвідувачі переходять на
`/login?returnUrl=...`, `Manager`/`WarehouseWorker` — на `/dashboard`, і лише `Admin` потрапляє
на сторінки. API — жорстка межа — кожен ендпоінт, використаний тут, має
`[Authorize(Roles = "Admin")]`, тож не-адміни отримують 401/403, навіть якщо обійдуть UI.

- **`/admin/users`** — таблиця акаунтів з пагінацією (пошук за email/ім'ям/прізвищем, фільтри статусу й ролі,
  20 на сторінку). Очікуючі акаунти можна активувати, активні/очікуючі — заблокувати
  після підтвердження, заблоковані — розблокувати; ролі змінюються в модальному вікні. Рядок поточного
  адміністратора доступний лише для читання («Ваш акаунт»), і API відхиляє самоблокування та
  самозміну ролі з 400. Користувачі ніколи не видаляються — блокування є м'якою альтернативою, і
  заблокований акаунт отримує українську 403 при вході.
- **`/admin/outbox`** — лічильники черги (pending/failed/processed, остання доставка, час перевірки),
  фільтр processed, рядки з пагінацією, похідний статус, кількість повторів і текст помилки. Payload
  відкривається в модальному вікні monospace лише для читання; retry (з попередженням про повторну доставку/ідемпотентність для
  вже оброблених рядків), «Обробити зараз» і «Очистити оброблені» (N днів, `0` = усі) повторно використовують
  ендпоінти Етапу 23. Автооновлення немає — сторінка перезавантажується на вимогу і після кожної
  дії.
- **`/admin/messaging`** — монітор черг RabbitMQ (Етап 30): глибина черг (ready/unacked/
  consumers) і badge DLQ/Робоча через Management API; панель DLQ-повідомлень відкривається ТІЛЬКИ
  для `_error`-черг — peek робочої черги через AMQP конкурував би з її консьюмерами. Payload
  відкривається в модальному вікні з pretty-print JSON, replay виконується прямою дією з тостом,
  що несе український текст бекенду, а discard — через підтверджувальне модальне вікно. Помилки
  брокера доходять дослівно (українські 503/404-тексти). Автооновлення немає — сторінка
  перезавантажується на вимогу і після кожної дії.

### UX створення замовлення в Sales (`/sales/create`, Етап 26)

Форма замовлення зберігає свій макет, але замінює `<select>` продукту на inline-пошук і
зберігає незавершену роботу:

- **Автодоповнення продуктів** — спільний `UiAutocomplete` фільтрує вже завантажений каталог
  локально, без урахування регістру за SKU або назвою. Підтримує ↑/↓/Enter/Esc, закривається кліком зовні,
  і рендерить кожен варіант як `code · name — price` з підказкою залишку на складі; товари без
  залишку на вибраному складі залишаються видимими, але недоступними. Товари, які вже
  додані в інший рядок, виключені — натомість збільшуйте кількість. Вибраний рядок зберігає
  ціну й підказку залишку, тож жодних додаткових HTTP-запитів не робиться.
- **Чернетки в Local Storage** — кожна зміна форми записується в
  `moduloerp:order-create-draft` після 300 мс debounce (склад, клієнт, списані бали,
  id/кількості товарів і позначка `savedAt`; вибір клієнта належить CRM-пікеру, тож вільний
  текст не зберігається). Відкриття `/sales/create` автоматично відновлює чернетку, перезавантажує залишки й
  котирування, і показує сповіщення «Відновлено незбережену чернетку від …» плюс заголовну дію «Очистити
  чернетку». Успішне збереження очищає чернетку перед переходом на `/sales`,
  порожня форма видаляє ключ, а пошкоджений або чужий JSON ігнорується й видаляється. Збої
  сховища (квота, приватний режим) ковтаються, щоб форма продовжувала працювати.
- **Обсяг** — чернетка лише локальна для браузера: жодного бекенд-статусу замовлення `Draft`, жодної
  синхронізації між пристроями і жодних чернеток для інших сторінок.

### Файлова генерація (Етап 27)

Згенеровані документи формуються в пам'яті із збережених даних і завантажуються
прямо з браузера:

- **PDF-рахунок** — `GET /api/finance/invoices/{id}/pdf` (Admin/Manager) рендерить
  український A4-рахунок QuestPDF з незмінного знімка рахунку (шапка, клієнт,
  мета-блок, таблиця позицій, підсумки й підвал; форматування грошей/дат `uk-UA`), тож
  пізніша зміна каталогу не може переписати виданий документ. Невідомий рахунок — 404.
  Сторінка деталей рахунку має кнопку «Завантажити PDF накладну».
- **Експорт руху товарів** — `GET /api/stocks/movements/export?format=xlsx|csv`
  (Admin/Manager/WarehouseWorker) будує журнал за допомогою EPPlus (.xlsx: стилізований
  закріплений рядок заголовка, автофільтр, формат дат) або CSV (UTF-8 BOM,
  роздільник `;`) з тими самими фільтрами за складом/типом/датою та сортуванням
  від новіших до старіших, як у журналі; пагінація ігнорується, бо експорт завжди
  містить усі відповідні рядки. Невідомий або відсутній `format` → 400.
  Сторінка `/movements` має кнопки «Експорт у Excel»/«Експорт у CSV» біля фільтрів.
- **Ліцензії** — сервіс PDF встановлює ліцензію QuestPDF Community, а некомерційна
  ліцензія EPPlus заявлена для організації «ModuloERP»; комерційне використання
  потребує платних ключів. `Microsoft.Bcl.Cryptography` зафіксовано на 10.0.16, щоб зняти
  попередження NU1903, яке тягнули нові пакети.

### Доставка та фіскалізація (Етап 28)

Інтеграції з перевізниками та ПРРО живуть за типізованими `HttpClient`; кожен wire-контракт
застаблено в тестах loopback-серверами `HttpListener`, ніколи не справжніми сервісами:

- **Перевізники (Nova Poshta / Ukrposhta)** — `ERP.Modules.Delivery` володіє схемою
  `delivery` (`DeliveryProviders`, сіяні міграцією, `Shipments` з унікальним `OrderId`,
  `ShipmentTracking` лише з дописуванням). З Stage 31 Крок 4 Delivery не має посилання
  на Sales: одержувача замовлення розв'язує `IOrderReader` (відсутнє → 404), а дзеркало
  трекінгу застосовує бік Sales через посткомітні факти.
  `POST /api/delivery/shipments` (Admin/Manager) створює ТТН у перевізника і після
  коміту публікує `ShipmentSynced` — Sales застосовує дзеркало
  `TrackingNumber`/`ShippingProviderId`/`DeliveryCost`/`DeliveryStatus = Created`
  (eventual consistency; збій публікації — лише warning, ніколи 500; sweep `/sync`
  репаблішить нетермінові відправлення — self-heal); повтор — 409, збій перевізника —
  502 (`DeliveryApiException`) і нічого не зберігається. `.../sync` і `sync-all`
  опитують статуси перевізника, дописують рядки трекінгу й публікують факт дзеркала;
  термінові статуси ніколи не регресують. Коли перевізник повідомляє `Delivered`,
  синхронізація публікує `ShipmentDelivered` (best-effort), а Sales застосовує
  перехід у `Shipped` (штампує `ShippedAt`); зафіксований перехід у `Shipped`
  повертається до Delivery через outbox, який локально просовує відправлення
  `Created → InTransit` (без виклику перевізника, без рядків трекінгу). **Відоме обмеження:** JSON-конверт NP v2.0 і весь
  контракт Ukrposhta — best-effort заготовки (ключів немає, перевірити не чим);
  відображення ізольоване по кожному перевізнику для подальшої заміни.
- **ПРРО (Checkbox / Вчасно.Каса)** — `finance."FiscalReceipts"` (унікальний `OrderId`).
  Outbox-обробник Finance фільтрує `OrderStatusChangedCommittedEvent` до
  `NewStatus == Paid` і виписує чек з налаштованим `Fiscal:ActiveProvider`; збій
  постачальника зберігає рядок `Failed` з повідомленням про помилку й ніколи не блокує
  замовлення. Admin `POST /api/fiscal/receipts/{id}/reissue` повторює через власного
  постачальника чека: повторна відмова відповідає 200 з оновленим рядком `Failed`
  (результат — це дані), повторна відправка `Sent`/`Acknowledged` — 400. **Відоме
  обмеження:** обидва wire-контракти постачальників — непідтверджені заготовки,
  ізольовані у власних файлах.
- **Налаштування** — ключі ніколи не живуть у репозиторії: `Delivery:<Carrier>:BaseUrl/ApiKey/
  TimeoutSeconds` і `Fiscal:<Provider>:BaseUrl/ApiKey/TimeoutSeconds` + `Fiscal:
  ActiveProvider` через `appsettings.json`-заглушки + User Secrets. `GET
  /api/delivery/providers` ніколи не віддає ключі (лише готовність `hasApiKey`).
- **Фронтенд** — `/delivery` (посилання сайдбару «📬 Доставка» для Admin/Manager): список
  відправлень з фільтрами за перевізником/статусом, модалка «Створити ТТН» (лише Paid
  замовлення, передзаповнення знімка отримувача), sync-all і сторінка деталей з історією
  трекінгу; `/fiscal` (лише Admin, за `adminGuard`, сайдбар «💳 Фіскалізація»): список
  чеків з фільтрами за постачальником/статусом і «Перевідправити» для рядків `Failed`.
  Список замовлень Sales показує колонку доставки (трек-номер + бейдж статусу) з
  «Створити ТТН» для Paid замовлень, а форма створення приймає необов'язкових
  перевізника + вартість доставки (обидва можуть пізніше перезаписатися ТТН).
- **Залежності** — Етап 28 ґрунтується на Етапі 19 (рахунки/статуси замовлень), Етапі 21
  (`OrderStatusChangedCommittedEvent`) та Етапі 23 (outbox, що надійно доставляє події
  фіскалізації/трекінгу); власних бізнес-правил оплати він не вводить.

## Реалізовано (Етапи 1–31)

| Етап | Що зроблено |
|---|---|
| 1. Ініціалізація бекенду | Solution + 4 проєкти, пакети NuGet, `docker-compose.yml`, рядок підключення, `DbContext` на модуль з `HasDefaultSchema(...)`, реєстрація DI, запуск Swagger |
| 2. Core БД | `User` (+ `UserRole`: Admin, Manager, WarehouseWorker), сутності `CoreItem`, конфігурація Fluent API (обмеження довжини, унікальні індекси, `HasConversion<string>()`, точність ціни), міграція `InitialCore` |
| 3. Автентифікація | Конфіг `JwtSettings`, `IJwtTokenService`/`JwtTokenService` (claims: sub, email, name, role; HMAC-SHA256), `AddAuthentication().AddJwtBearer()` + `UseAuthentication()/UseAuthorization()`, `RegisterRequestDto`/`LoginRequestDto`/`AuthResponseDto`, `AuthController` (`register`/`login` з BCrypt), тестові RBAC-ендпоінти (`/user-test`, `/admin-only`) |
| 4. Angular + Tailwind-оболонка | `erp-frontend` (standalone + роутинг), Tailwind v4, структура папок (`core/`, `shared/`, `features/`, `layout/`), компоненти `sidebar` / `header` / `app-layout`, роутинг через `AppLayout` + `dashboard` |
| 5. Спільний шар фронтенду | `ApiService` (`http://localhost:5001/api` + get/post/put/delete), функціональний `authInterceptor` (додає `Authorization: Bearer <token>`), standalone `ui-button` (варіанти, спінер завантаження), `ui-table` (налаштовувані колонки), `ui-modal` (`isOpen`/`isOpenChange`), `ui-input` (Reactive Forms, помилки валідації) |
| 6. Бекенд Inventory | Сутності `Warehouse` / `Stock`, FluentValidation (`CreateWarehouseValidator`, `UpdateStockValidator`), `WarehouseDto` / `StockDto` / `AdjustStockDto`, міграція `InitialInventory`, `IInventoryService`/`InventoryService` (`GetStocksByWarehouseAsync`, `AdjustStockAsync` з read-join до Core для назв товарів), `WarehousesController` + `StocksController` із захистом за ролями |
| 7. Фронтенд Inventory | `InventoryService` (через `ApiService`), лінивий чанк `INVENTORY_ROUTES`, сторінки `WarehouseList` + `StockManagement` (ручне введення ItemId — без ендпоінта каталогу), пункт сайдбару `📦 Складський облік`, заголовки маршрутів через `withComponentInputBinding()`; ручний E2E пройдено (201 склад, коригування запасів + список) |
| 8. Auth UI | `auth.models`, `AuthService` (сирий JWT у `erp_auth_token` + JSON користувача, `redirectAfterAuth()`), `authGuard`/`guestGuard`, утиліта `isHttpError`, обгортка `AuthCard`, сторінки входу/реєстрації, живий header (відображуване ім'я + вихід); 19 spec-файлів / 38 тестів зелені; ручний E2E пройдено (реєстрація → перехід за роллю → вихід очищає сесію) |
| 9. Бекенд Sales | `Order`/`OrderItem`/`OrderStatus`, `CreateOrderDto` (+ `Dictionary<string,string> CustomerInfo`, `WarehouseId`) / `OrderDetailsDto`, `SalesDbContext` + `InitialSales` (`jsonb`, рядковий статус, `numeric(10,2)`, каскад), `ISalesService`/`SalesService` (транзакція, історичний `BasePrice`, дедупліковані підсумки, публікує `OrderCreatedEvent`), `OrdersController` (`[Authorize]`, `ValidationProblem`, список із пагінацією + деталі), `CreateOrderValidator` (ключ телефону обов'язковий без урахування регістру, склад обов'язковий); E2E закриття довів історичне ціноутворення (каталог 1500→9999, збережений підсумок замовлення лишається 4500) |
| 10. Події MediatR | MediatR 14.2.0 у Core/API/Sales/Inventory, сканування збірок `ConfigureMediatR`, незмінний запис `OrderCreatedEvent` у `ERP.Core/Events`, публікація всередині транзакції продажу (збій обробника ⇒ відкат), `OrderCreatedEventHandler` в Inventory (зменшити або кинути `InsufficientStockException` → 409); живий E2E: запас 10→7 при продажу, замовлення на 100 одиниць → 409 із незмінним запасом і нулем нових рядків замовлень |
| 11. Фронтенд Sales | `CatalogItemDto`/`CatalogService` + `GET /api/items` (каталог лише для читання для довідки цін), `SalesService` (через `ApiService`: `getOrders()`/`getOrder()`/`createOrder()`/`getCatalogItems()`), лінивий чанк `SALES_ROUTES` (`/sales` → `OrderList`, `/sales/create` → `OrderCreate`), `OrderCreate` (типізована форма `FormBuilder`: вибір складу, ім'я/телефон клієнта, `FormArray` рядків товарів з випадаючим списком каталогу + підказки наявності за складом + недоступні варіанти з нульовим залишком, живий підсумок через `valueChanges`, українське повідомлення 409; рядки `track $index` за NG0956), `OrderList` (`UiTable`: колонки номер/дата/телефон/сума/статус, «+ Нове замовлення» → `/sales/create`), пункт сайдбару `💰 Продажі`; 22 spec-файли / 46 тестів зелені; ручний E2E пройдено (замовлення з 3 рядків → перехід → історія показує новий рядок) |
| 12. Тестування/аудит | `ERP.IntegrationTests` на спільному Testcontainers PostgreSQL (`TestFixture`, твердження на основі дельт), журналювання аудиту подій MediatR (рядки `[Audit]`), прохід рефакторингу |
| 13. Рефакторинг Inventory | CRUD складів наскрізно (PUT/DELETE + таблиця + акордеон + діалог переміщення), потік статусів замовлення (`PATCH /api/orders/{id}/status`, лише Admin/Manager, `InvalidOrderStatusTransitionException` → 409), компенсація скасування (nullable `Order.WarehouseId` + `RefundRequired` + `OrderCancelledEvent` в одній транзакції Sales: Paid→Cancelled повертає запас + прапорець повернення коштів, Shipped→Cancelled заборонено), список замовлень з розгортуваними рядками, скасовані видимі типово + фільтр, ручна маска телефону, спільні `formatMoney`/`formatPhone`/`sort`, `align` у `UiTable`, заголовок сторінки з маршруту `title` |
| 14. Каталог продуктів | `POST /api/items` (звичайний `[Authorize]`, щоб працівники складу могли швидко створювати; міграція `ItemName255`) + сторінка `/catalog` із сортованою `UiTable` + міні-форма швидкого створення в модальному вікні операції зі складом (створити й одразу оприбуткувати в одному потоці) |
| 15. Рух запасів | Сутність журналу `StockMovement` (міграція `AddStockMovements`) + логування в обробниках adjust/transfer/order-created/order-cancelled (`CreatedBy` з `User.Identity.Name`; рядки від замовлень використовують `"Замовлення #id"`) + `GET /api/stocks/movements` (з пагінацією, фільтри за складом/типом/датою, найновіші першими, переміщення збігається за будь-якою ногою) + сторінка журналу `/movements` (фільтри + пейджер + бейджі In/Out/Transfer) |
| 16. Аналітика дашборда | Модуль `ERP.Modules.Analytics` лише для читання + `GET /api/analytics/summary` (KPI: товари/склади/активні замовлення цього місяця) + `GET /api/analytics/low-stock?threshold=5` (від найтонших, read-join Core/Inventory) + дашборд підключено до живих даних (KPI-картки зі скелетонами + inline-помилки, таблиця попереджень із червоними рядками `bg-red-50` для нульового залишку через адитивний `UiTable.rowClass`, кількість вирівняна праворуч, як ціни в каталозі); 43 бекенд / 160 фронтенд тестів зелені |
| 17. Профіль користувача й налаштування | `GET /api/profile/me` (id з JWT; `Email`/`FirstName`/`LastName`/`Role`/`CreatedAt`; імена додані до `User` через `AddUserNames`) + `POST /api/profile/change-password` (FluentValidation: ≥ 8 символів, цифра, спецсимвол, збіг підтвердження; старий пароль перевіряється BCrypt; помилка `CurrentPassword` при невідповідності) + випадаюче меню акаунта в header (CDK overlay: «Мій профіль» / «Вийти») + лінива сторінка `/profile` (картка особистих даних лише для читання з українським бейджем ролі, форма пароля з дзеркальною клієнтською валідацією й тостом успіху, світла/темна тема через `ThemeService` зі збереженням у `localStorage`); 53 бекенд / 192 фронтенд тести зелені |
| 18. Покращення профілю й підтвердження реєстрації | Перемикач теми перенесено в меню акаунта в header; форма пароля згорнута в акордеон; сторінка профілю редагує ім'я/прізвище та email через `PUT /api/profile/update-info` (імена обов'язкові, збереження недоступне до реальної зміни, повне ім'я в header синхронізується); зміна email вимагає поточного пароля, перевіреного BCrypt **до** перевірки унікальності; реєстрація вимагає імені/прізвища і зберігає нові акаунти як `PendingApproval` (міграція `AddUserStatus` лишає наявних користувачів `Active`), повертає `202` без токена і блокує вхід `403`, доки адміністратор не активує акаунт; `Username` повністю видалено (міграція `RemoveUserName` заповнює `FirstName`, claim name JWT/відображуване ім'я тепер використовують `FirstName LastName`, застарілі сесії мігрують при завантаженні); 71 бекенд / 209 фронтенд тестів зелені |
| 19. Фінанси й бухгалтерія | `ERP.Modules.Finance` (схема `finance`) + `InitialFinance`: рахунки автоматично створюються з зафіксованих продажів через `OrderCommittedEvent`/`OrderCancelledCommittedEvent` (публікуються **після** фіксації, тож збій Finance логується, а не повертається; `/api/finance/invoices/sync` відновлює відсутні, ідемпотентно на замовлення), ручні транзакції доходів/витрат з конвертацією в базову валюту, підсумок за період (дохід/витрати/чистий прибуток), курси валют НБУ з оновленням + довідкою за датою; лінивий фронтенд `/finance` (список і деталі рахунків, транзакції, підсумок, курси); матриця авторизації 401/403 (`FinanceAuthTests`) |
| 20. Закупівлі й постачальники | `ERP.Modules.Purchasing` (схема `purchasing`): постачальники з умовами + soft delete, прайс-листи на постачальника (`SupplierItem`, валюта успадкована від постачальника), замовлення на закупівлю (`Draft → Ordered → Received`/`Cancelled`, номери `PO-{yyyy}-{id:D6}`, ціни з прайс-листа або ручні, групування дубльованих рядків), надходження, що оприбутковують Inbound-запас через `PurchaseOrderReceivedEvent` з ідемпотентністю на рівні документа (`StockMovement.Reference = "PO-{id}"`, шлях відновлення `/repost` лише для Admin), правила поповнення (унікальна пара склад+товар) з пропозиціями на правило й автогенерованими `Draft`-замовленнями, згрупованими за постачальником+складом, плюс фоновий воркер за згодою (`Purchasing:AutoReorderEnabled`); лінивий фронтенд `/purchasing` (постачальники, деталі/прайс-лист постачальника, список замовлень із receive/repost, створення/редагування, правила поповнення + пропозиції); 140 бекенд / 320 фронтенд тестів зелені |
| 21. CRM і лояльність | `ERP.Modules.CRM` (схема `crm`): клієнти (`CUS-{sequence:D6}`, нормалізація українського телефону, дубль телефону/email → 409, Active/Inactive/Blocked), таймлайн взаємодій лише з дописуванням, акаунти лояльності + леджер (рівні Bronze/Silver/Gold/Platinum з базовими знижками 0/3/5/7 %, 1 бал = 1 грн, списання обмежене 20 % від subtotal і балансом), правила знижок (відсоток/фіксована сума, таргетинг за рівнем/сегментом/мінімальною сумою/терміном дії, пріоритет, soft delete), оцінювання RFM + метрики LTV, перераховані з проєкції `CustomerOrders`, Admin-ендпоінти reconcile/metrics і фоновий воркер оновлення сегментів за згодою; оформлення продажу в Sales тепер приймає `customerId` + `redeemPoints`, зберігає знімок клієнта та розбивку ціни, а read-only ендпоінт котирування цінує замовлення; посткомітні обробники резервують/нараховують/відновлюють бали й синхронізують статуси; лінивий фронтенд `/crm` (список/картка клієнта, правила знижок, спільний `CustomerPicker`) плюс інтеграція зі створенням/списком замовлень Sales; 222 бекенд / 416 фронтенд тестів зелені |
| 22. CQRS read-моделі | `ERP.Modules.Analytics` отримав `AnalyticsDbContext` (схема `analytics`: read-моделі товару, складу, stock-level, руху запасів і замовлень + контрольні точки проєкцій). GET дашборда/low-stock/запасів/руху переведено на запити MediatR над read-моделями (без міжконтекстних join'ів у шляху запиту). `ItemChangedEvent`/`WarehouseChangedEvent`/`StockLevelChangedEvent` і посткомітні події замовлень/закупівель живлять ідемпотентні обробники проєкцій з обмеженою чергою та страхувальним скануванням журналу запасів (`Analytics:ProjectionMode=Background`; `Inline` у тестах). Admin `/api/analytics/read-models/status\|rebuild\|reconcile` звітує й виправляє дрейф; rebuild упорядкований за залежностями та ідемпотентний. Читання — eventually consistent, відповіді команд несуть зафіксований рядок, а `StockManagement` оновлюється локально замість перезавантаження; 252 бекенд / 420 фронтенд тестів зелені |
| 23. Транзакційний outbox | `core."OutboxMessages"` + `IOutbox`/`Outbox` (рядок пишеться в бізнес-транзакції) + polling-публікатор `OutboxProcessor` (новий DI-скоуп на повідомлення, `ProcessedAt`/`Retries`/`Error`, ліміт повторів). Sales/Inventory/Catalog/Purchasing ставлять свої посткомітні події в чергу через нього, а критичні для запасів події замовлень залишаються транзакційними. Кожен споживач ідемпотентний, а заголовок і рядки рахунку Finance атомарні. Admin `/api/core/outbox` (list/status/retry/process-now/cleanup) плюс черга outbox у статусі read-моделей. Доставка at-least-once; без брокера до міграції Етапів 30–38; 273 бекенд / 420 фронтенд тестів зелені |
| 24. Інтерактивні графіки й дашборди | `GET /api/analytics/sales-dynamics?from=&to=&groupBy=day\|month` (кількість замовлень + виручка на UTC-бакет, скасовані виключені, `to` на весь день, 400 при зворотному діапазоні) і `GET /api/analytics/orders-by-warehouse` (кількість + виручка на склад, за спаданням кількості) над `OrderReadModels` Етапу 22. Фронтенд `chart.js` 4 + `ng2-charts` 10 через `UiChart` з урахуванням теми (палітри line/bar/pie, кольори осей/сітки/легенди/тултіпів, стани skeleton/empty/error), завантажується з лінивим чанком `/dashboard`; лінійний графік виручки з перемикачем `day`/`month`, пончик orders-by-warehouse, селектор діапазону (поточний місяць/3/6/12) на інклюзивному UTC-вікні, незалежне завантаження кожного графіка й обмеження висоти 240px нижче 640px; перемикач темної теми перефарбовує графіки наживо; 284 бекенд / 447 фронтенд тестів зелені |
| 25. Admin UI (користувачі + outbox) | `UserStatus.Blocked` + 403 при вході заблокованого і `UserAdminService` в Core, `UsersController` лише для Admin (`GET /api/users` з пагінацією, пошуком/фільтрами статусу й ролі, `GET /api/users/{id}`, `PATCH .../activate\|block\|unblock\|role` плюс уніфікований `.../status`; самоблокування/самозміна ролі → 400, невідомий id → 404). Лінива область `/admin` за `adminGuard` (анонім → вхід з `returnUrl`, інші ролі → дашборд) з посиланнями сайдбару «Користувачі»/«Черга повідомлень» лише для Admin. `/admin/users` підтримує активацію, блокування/розблокування, зміну ролей у модальному вікні, рядок самого себе лише для читання, фільтри й пагінацію; `/admin/outbox` показує лічильники, фільтр processed, перегляд payload і retry/process-now/cleanup поверх ендпоінтів Етапу 23. Тести: 10 `UserAdminTests`, 4 тести guard, 12 spec `UserList` + 11 `OutboxList`; 295 бекенд / 480 фронтенд тестів зелені |
| 26. UX створення замовлення в Sales | Спільний `UiAutocomplete` (локальна фільтрація назви/SKU без урахування регістру, ↑/↓/Enter/Esc, закриття кліком зовні, недоступні варіанти без залишку) замінює `<select>` продукту на `/sales/create`; кожен рядок показує code/name/price і підказку залишку на складі, а вже додані товари виключено. Форма зберігається в Local Storage (`moduloerp:order-create-draft`, debounce 300 мс: склад, id клієнта, списані бали, id/кількості товарів, `savedAt`) і відновлюється при відкритті з українським сповіщенням, перезавантаженими залишками/котируванням і дією «Очистити чернетку»; пошкоджений JSON відкидається, порожня форма видаляє ключ, а успішне збереження очищає його перед переходом. Тести: 11 `UiAutocomplete` + 6 `order-draft` + нові кейси `OrderCreate`; 508 фронтенд тестів зелені, бекенд без змін, ручний E2E пройдено 2026-12-15 |
| 27. Файлова генерація | QuestPDF рендерить український A4-рахунок PDF (`GET /api/finance/invoices/{id}/pdf`; 404 для невідомого) з незмінного знімка рахунку, а EPPlus експортує журнал руху товарів як .xlsx (стилізований закріплений заголовок, автофільтр, формат дат) або CSV (UTF-8 BOM, `;`-роздільник) з фільтрами журналу за складом/типом/датою та сортуванням від новіших до старіших (`GET /api/stocks/movements/export?format=xlsx\|csv`; невідомий формат → 400). Фронтенд: `ApiService.download` + спільний `saveBlob`, кнопка «Завантажити PDF накладну» на деталях рахунку та «Експорт у Excel»/«Експорт у CSV» у журналі рухів. Ліцензії QuestPDF Community / EPPlus non-commercial; 304 бекенд / 520 фронтенд тестів зелені |
| 28. Доставка та фіскалізація | `ERP.Modules.Delivery` (схема `delivery`: `DeliveryProviders` сіяно, `Shipments` з унікальним `OrderId`, `ShipmentTracking` лише з дописуванням) з типізованими клієнтами Nova Poshta / Ukrposhta: створення ТТН (409 дублікат, 502 збій перевізника через `DeliveryApiException`), синхронізація трекінгу/sweep, best-effort відвантаження замовлення при `Delivered → Shipped` і outbox-слухач, що просовує `Created → InTransit`; замовлення отримали дзеркало доставки (`TrackingNumber`/`ShippingProviderId`/`ShippedAt`/`DeliveryCost`/`DeliveryStatus`). Finance отримав `FiscalReceipts` + типізовані клієнти Checkbox / Вчасно.Каса: outbox-обробник фіскалізує зафіксований перехід у `Paid` (збій постачальника → рядок `Failed`, замовлення ніколи не блокується), а Admin-reissue повторює через постачальника чека (повторна відмова = 200). `/api/delivery/*` (Admin/Manager) і `/api/fiscal/*` (Admin); ключі через конфігурацію `Delivery:*`/`Fiscal:*`, ніколи в репозиторій. Фронтенд: `/delivery` (список + фільтри, модалка створення ТТН, sync-all, деталі з історією трекінгу), `/fiscal` (Admin-список чеків + «Перевідправити»), колонка доставки в списку замовлень Sales + «Створити ТТН», префілд перевізника/вартості у створенні замовлення (зі збереженням у чернетці); 344 бекенд / 627 фронтенд тестів зелені; wire-контракти перевізників/ПРРО — задокументовані заготовки до отримання ключів |
| 29. Контейнеризований dev-стек і моніторинг | Повний dev-стек `docker compose` — контейнеризовані `erp_api` (:5010) / `erp_frontend` (:4300, nginx same-origin-проксі `/api` + runtime `config.js` з `ERP_API_URL`) поряд з `erp_db`, моніторинг Prometheus + Grafana + postgres_exporter (9090/3000), `/health*`-ендпоінти (Admin/Manager) та анонімний `/metrics` (prometheus-net), GitHub Actions CI (build/test/docker-build на push/PR) |
| 30. RabbitMQ та інтеграційні контракти | Композиційний корінь `ERP.Messaging` (MassTransit зафіксовано на останню Apache-2.0 лінію 8.5.x; bus реєструється лише коли `Messaging:Mode != InProcess` і `RabbitMq:Enabled`) + `ERP.Contracts` — незмінні integration-event рекорди без жодних package/project-посилань; брокер (`erp_rabbitmq`, AMQP 5672 / Management 15672) входить до dev-стеку, а Admin queue/DLQ-ендпоінти працюють через нього |
| 31. Розділення меж сервісів | Жоден модуль не посилається на інший (CRM/Delivery/Purchasing скинули посилання на Sales/Inventory); крос-модульні читання через read-контракти `ERP.Contracts` (`ICatalogReader`/`IOrderReader`/`IInventoryReader` + snapshot-DTO), побічні ефекти через integration-події (Finance↛Sales через `InvoicePaid`/`InvoiceVoided`, ADR 0003; Delivery дзеркалить відправлення post-commit фактами; CRM reconcile відтворює журнал Stage 23); `ERP.ArchitectureTests` (96 metadata-only правил, CI fail-fast-крок); канонічні маршрути `/api/v1` + аліас `/api`, `X-Correlation-Id` end-to-end і карта «маршрут → сервіс» (`Docs/Architecture/Api-Route-Ownership.md`) |

## Початок роботи

### Передумови

- .NET 10 SDK (включає глобальний інструмент `dotnet-ef`: `dotnet tool install --global dotnet-ef`)
- Node.js + Angular CLI 21 (`npm i -g @angular/cli`)
- Docker Compose (PostgreSQL + контейнеризований стек API/фронтенду/моніторингу + брокер RabbitMQ)

### 1. Запуск бази даних

```bash
docker compose up -d
```

Контейнер `erp_postgres_db`, БД `modulo_erp_db`, користувач `erp_admin`, хост-порт `5432`.
Із Stage 29 Крок 4 та сама команда піднімає повний dev-стек (із Stage 32 Крок 5
публічний вхід — шлюз на `5010`, фронтенд на `4300`, моніторинг — див. §7);
для бази даних окремо — `docker compose up -d erp_db`.

Із Stage 32 Крок 3 стек також використовує окрему БД `erp_inventory` (винесений
Inventory-сервіс і, перехідно, `InventoryDbContext` моноліту). Свіжий volume отримує
її автоматично із `docker/postgres/init/01-databases.sql` (монтується read-only;
postgres виконує init-скрипти лише на **порожньому** `pgdata`). Для існуючого
dev-тому створіть її вручну:

```bash
docker exec erp_postgres_db psql -U erp_admin -d postgres -c "CREATE DATABASE erp_inventory;"
```

### 2. Налаштування секретів (обов'язково)

`appsettings.json` містить шаблон `ConnectionStrings:DefaultConnection` з **порожнім** паролем і порожнім `JwtSettings:Secret`. Не комітьте реальні значення — використовуйте User Secrets (id секрету вже є в `ERP.API.csproj`). Хост вимагає `DatabaseSettings:Password` і падає на старті без нього; він перезаписує пароль шаблону.

```bash
dotnet user-secrets set "DatabaseSettings:Password" "erp_secure_password123" --project ERP.API
dotnet user-secrets set "JwtSettings:Secret" "<long_random_secret_min_32_chars>" --project ERP.API
# За бажанням: перевизначити весь шаблон (host/port/db/user), а не лише пароль.
# dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Host=localhost;Port=5432;Database=modulo_erp_db;Username=erp_admin;Password=..." --project ERP.API
```

`JwtSettings:Issuer` (`ModuloERP.API`), `Audience` (`ModuloERP.Angular`), `ExpiryInMinutes` (60) вже мають типові значення в `appsettings.json`.

Ключі перевізників і ПРРО (Етап 28) — **необов'язкові для запуску** — API стартує без них — але створення/синхронізація ТТН відповідатиме 502, а фіскальні чеки лишатимуться в рядках `Failed`, доки не встановите їх через User Secrets:

```bash
dotnet user-secrets set "Delivery:NovaPoshta:ApiKey" "<np key>" --project ERP.API
dotnet user-secrets set "Delivery:Ukrposhta:ApiKey" "<ukr key>" --project ERP.API
dotnet user-secrets set "Fiscal:Checkbox:ApiKey" "<checkbox key>" --project ERP.API
dotnet user-secrets set "Fiscal:ActiveProvider" "Checkbox" --project ERP.API
```

**Ще немає реальних ключів — локальні стаби.** Для розробки та ручних E2E-прогонів API перевізників/ПРРО можна замінити беззалежним Node-стабом (`scripts/e2e-stub-server.mjs`, лише loopback): NP `9901`, UP `9902`, Checkbox ПРРО `9903` + некерований control-plane на `9900`.

```bash
# термінал 1 — запустити стаби
node scripts/e2e-stub-server.mjs
# термінал 2 — направити конфігурацію на них (стаб ігнорує значення ключа), далі перезапустити API
dotnet user-secrets set "Delivery:NovaPoshta:BaseUrl" "http://127.0.0.1:9901/" --project ERP.API
dotnet user-secrets set "Delivery:NovaPoshta:ApiKey" "e2e-stub-key" --project ERP.API
dotnet user-secrets set "Delivery:Ukrposhta:BaseUrl" "http://127.0.0.1:9902/" --project ERP.API
dotnet user-secrets set "Delivery:Ukrposhta:ApiKey" "e2e-stub-key" --project ERP.API
dotnet user-secrets set "Fiscal:Checkbox:BaseUrl" "http://127.0.0.1:9903/" --project ERP.API
dotnet user-secrets set "Fiscal:Checkbox:ApiKey" "e2e-stub-key" --project ERP.API
```

`POST http://127.0.0.1:9900/__control` править стаби на льоту (`npStatusText`, `ukStatusText`, `rejectCreates`, `rejectStatusPolls`, `rejectIssues`, лічильники — наприклад, `{"npStatusText":"delivered"}` змусить наступний опит отримати статус Delivered); `GET /__state` показує поточні значення.

**Щоб прибрати стаби** — видаліть шість налаштувань вище (API повернеться до заглушок `appsettings.json`) і зупиніть термінал зі стаби:

```bash
dotnet user-secrets remove "Delivery:NovaPoshta:BaseUrl" --project ERP.API
dotnet user-secrets remove "Delivery:NovaPoshta:ApiKey" --project ERP.API
dotnet user-secrets remove "Delivery:Ukrposhta:BaseUrl" --project ERP.API
dotnet user-secrets remove "Delivery:Ukrposhta:ApiKey" --project ERP.API
dotnet user-secrets remove "Fiscal:Checkbox:BaseUrl" --project ERP.API
dotnet user-secrets remove "Fiscal:Checkbox:ApiKey" --project ERP.API
```

Ніколи не направляйте реальні ключі перевізників на стаби — control-plane не має автентифікації.

### 3. Застосування міграцій

```bash
dotnet ef database update --context CoreDbContext       --project ERP.Core               --startup-project ERP.API
dotnet ef database update --context InventoryDbContext  --project ERP.Modules.Inventory  --startup-project ERP.API
# CRM перед Sales: ReplaceCustomerInfoWithCrm заповнює crm."Customers"/"CustomerOrders".
dotnet ef database update --context CrmDbContext        --project ERP.Modules.CRM        --startup-project ERP.API
dotnet ef database update --context SalesDbContext      --project ERP.Modules.Sales      --startup-project ERP.API
dotnet ef database update --context FinanceDbContext    --project ERP.Modules.Finance    --startup-project ERP.API
dotnet ef database update --context PurchasingDbContext --project ERP.Modules.Purchasing --startup-project ERP.API
dotnet ef database update --context DeliveryDbContext   --project ERP.Modules.Delivery   --startup-project ERP.API
dotnet ef database update --context AnalyticsDbContext  --project ERP.Modules.Analytics  --startup-project ERP.API
```

Перевірте в pgAdmin/DBeaver: схеми `core` (`"Users"`, `"Items"`), `inventory` — в окремій БД `erp_inventory` (`"Warehouses"`, `"Stocks"`, `"StockMovements"`; див. нижче), `sales` (`"Orders"`, `"OrderItems"`), `finance` (`"Invoices"`, `"InvoiceItems"`, `"FinancialTransactions"`, `"CurrencyRates"`, `"FiscalReceipts"`), `purchasing` (`"Suppliers"`, `"SupplierItems"`, `"PurchaseOrders"`, `"PurchaseOrderItems"`, `"ReorderRules"`), `crm` (`"Customers"`, `"CustomerInteractions"`, `"CustomerOrders"`, `"LoyaltyAccounts"`, `"LoyaltyTransactions"`, `"DiscountRules"`), `delivery` (`"DeliveryProviders"`, `"Shipments"`, `"ShipmentTracking"`) і `analytics` (`"ItemReadModels"`, `"WarehouseReadModels"`, `"StockLevelReadModels"`, `"StockMovementReadModels"`, `"OrderReadModels"`, `"ProjectionCheckpoints"`) плюс `__EFMigrationsHistory`. `AnalyticsDbContext` мігрується останнім, після кожної вихідної схеми. Міграція `AddDeliveryIntegrationFields` сіє рядки перевізників Nova Poshta / Ukrposhta (id 1 і 2).

Після першої міграції `AnalyticsDbContext` на наявній базі наповніть сторону
читання один раз: `POST /api/analytics/read-models/rebuild` з Admin-токеном або встановіть
`Analytics:AutoBackfill=true` перед запуском API (великі бази мають використовувати
ручний rebuild). Без цього ендпоінти читання віддають порожні/неповні проєкції, хоча
вихідні схеми цілі.

**База даних Inventory `erp_inventory` (Stage 32 Крок 3).** Команда `InventoryDbContext`
вище тепер цільова в окрему БД `erp_inventory` (шаблон `ConnectionStrings:Inventory` в
`ERP.API/appsettings.json`; `ERP.Services.Inventory` ділить її). Розділ для dev-бази
виконано та перевірено так:

1. Застосувати 4 міграції Inventory до нової БД:
   `dotnet ef database update --context InventoryDbContext --project ERP.Modules.Inventory --startup-project ERP.Services.Inventory`
2. Перенести дані: `pg_dump --data-only` по таблицях у порядку FK
   (`Warehouses` → `Stocks` → `StockMovements`) із `modulo_erp_db.inventory` в
   `erp_inventory`; рядки outbox/inbox MassTransit лишені позаду (порожні).
3. Підняти identity-послідовності понад скопійовані `max(Id)` (pg_dump `setval`;
   наступне значення = max + 1 — ручний `RESTART` не знадобився).
4. Перевірити через `scripts/verify-inventory-migration.sql` — запустіть один і той
   самий скрипт проти **обох** баз і порівняйте вивід (кількості, max Id, суми
   Quantity, агрегати рухів, послідовності):
   `Get-Content scripts/verify-inventory-migration.sql -Raw | docker exec -i erp_postgres_db psql -U erp_admin -d <db> -tA`
   для `modulo_erp_db` та `erp_inventory`.

Обидва процеси (моноліт + `ERP.Services.Inventory`) ділять цю одну базу; стара схема
`modulo_erp_db.inventory` лишається до Stage 33/38 (безпека відкату) і має припинити
отримувати записи. Повсякденний відкат — прапорець шлюзу
(`Gateway:Routes:inventory:Enabled=false`; compose-енв `GATEWAY_INVENTORY_ENABLED` —
застосовується після перестворення контейнера; host dev — live reload `appsettings.json`);
поворот моноліту на рівні коду до
`modulo_erp_db.inventory` вимагав би зворотного копіювання даних
(`erp_inventory` → `modulo_erp_db.inventory`).

### 4. Запуск бекенду

Запустіть моноліт, винесений Inventory-сервіс і YARP-шлюз (Stage 32 Крок 1–2). Шлюз є точкою входу для фронтенду на `7001/5001`; більшість API він проксує до моноліту на `http://localhost:5100`, а із Stage 32 Крок 2 — Inventory-маршрути (`/api/warehouses`, `/api/stocks`) до `ERP.Services.Inventory` на `http://localhost:5101`.

```bash
dotnet run --project ERP.API --launch-profile https       # http://localhost:5100 (+ https://localhost:7100)
dotnet run --project ERP.Gateway --launch-profile https   # https://localhost:7001, http://localhost:5001
dotnet run --project ERP.Services.Inventory               # http://localhost:5101 — винесений Inventory-сервіс (Stage 32 Крок 2; потрібні RabbitMQ + шина)
```

Із Stage 32 Крок 2 `appsettings.Development.json` шлюза напряє кластер `inventory` на `http://localhost:5101/`. Сервіс вимагає інтеграційну шину (`Messaging:Mode` ≠ `InProcess` і запущений RabbitMQ — інакше падає на старті). Із Stage 32 Крок 3 моноліт і сервіс ділять окрему БД `erp_inventory` (кроки 1/3 вище); обидва процеси й далі споживають інтеграційні події Inventory — різні черги через `RabbitMq:ServiceName` (`erp-api` проти `erp-inventory`), ідемпотентність — natural keys `Reference`.

- Шлюз (http-профіль): `http://localhost:5001` (health: `/health/live`, `/health/ready`; metrics: `/metrics`)
- API моноліту: `http://localhost:5100`
- Inventory-сервіс: `http://localhost:5101` (health: `/health/live`, `/health/ready`, `/health`; metrics: `/metrics`; Swagger: `http://localhost:5101/swagger`)
- Swagger: `http://localhost:5100/swagger` (вставте JWT через кнопку Authorize; префікс `Bearer ` додається автоматично)

### 5. Запуск фронтенду

```bash
cd erp-frontend
npm install
npm start   # ng serve → http://localhost:4200
```

Сторінки входу/реєстрації (за `guestGuard`) + сторінки складу (за `authGuard`); header показує живого користувача з виходом. `ApiService` читає runtime-базу API з `window.__ERP_API_URL__` (`public/config.js`) і має запасний варіант `https://localhost:7001/api`; `authInterceptor` додає токен автоматично. `scripts/seed-test-users.ps1` засіває тестові акаунти (`admin/manager/worker@erp.local`); нові акаунти створюються як `PendingApproval` і мають бути активовані перед входом — адміністратор затверджує їх з `/admin/users` (`PATCH /api/users/{id}/activate`) або безпосередньо в базі (`UPDATE core."Users" SET "Status" = 'Active' WHERE "Email" = ...`).

### 6. Запуск тестів

```bash
# Бекенд (спершу зупиніть запущений ERP.API — він блокує DLL і ламає збірку)
dotnet test ERP.ArchitectureTests   # швидкі metadata-only архітектурні правила — без Docker (Stage 31 Крок 5; із Stage 32 Крок 2 також межі Inventory-сервісу)
dotnet test ERP.Gateway.Tests       # routing/auth/health шлюзу — in-process, без Docker (Stage 32 Крок 1)
dotnet test ERP.IntegrationTests
# Фронтенд
cd erp-frontend && npx ng test --watch=false && npx ng build
```

### 7. Контейнеризований стек і моніторинг (Stage 29 + 30 + 32)

```bash
docker compose up -d   # erp_db + erp_rabbitmq + erp_api + erp_gateway + erp_inventory + erp_frontend + erp_prometheus + erp_grafana + erp_postgres_exporter
```

- **erp_api** — контейнер API (кореневий `Dockerfile`, multi-stage SDK → `aspnet:10.0`). **Із Stage 32 Крок 5 (cutover) — лише internal:** опублікований порт `5010` перейшов до `erp_gateway`; зовнішній трафік входить через шлюз (або nginx-проксі на `:4300`). Секрети надходять із змінних середовища compose: `DatabaseSettings__Password` (literal, синхронізований з `erp_db`) і `JwtSettings__Secret` через `JWT_SECRET` (з dev-фолбеком). База має вже бути мігрована (крок 3) — контейнер очікує існуючу схему і ніколи не мігрує автоматично. Із Stage 32 Крок 3 `InventoryDbContext` моноліту теж читає окрему БД `erp_inventory` (енв `ConnectionStrings__Inventory`).
- **erp_gateway** (Stage 32 Крок 1; cutover Крок 5) — `http://localhost:5010` (опубліковано на `127.0.0.1:5010` — порт, що до cutover належав `erp_api`): публічний вхід контейнеризованого стеку. Кластер `inventory` вказує на `erp_inventory:8080` (Stage 32 Крок 2), кластер `monolith` — на `erp_api:8080`; nginx `erp_frontend` проксує сюди `/api/`. Довіряє `X-Forwarded-For/Proto` лише з Docker-мережі (`ForwardedHeaders__Enabled=true`, `KnownNetworks 172.16.0.0/12`, `ForwardLimit=1` — host dev лишає пересилання вимкненим). Зауваження: прямий опублікований шлях `:5010` обходить nginx, тож партиціювання anonymous rate-limit там — best-effort (захищений шлях — nginx на `:4300`). Rollback-прапорець `GATEWAY_INVENTORY_ENABLED=false` → перестворити контейнер (host dev — live reload `appsettings.json`). Prometheus скрапить його `/metrics` як job `erp_gateway`.
- **erp_inventory** (Stage 32 Крок 2; cutover Крок 5) — винесений Inventory-сервіс; опубліковано на `127.0.0.1:5101` для прямого зондування (трафік cutover лишається через `erp_gateway`). **Конфлікт:** host-інстанс (`dotnet run --project ERP.Services.Inventory`) теж біндиться на `5101` — compose-контейнер і host-запуск не можуть працювати одночасно. Працює з `Messaging__Mode=Broker` і `Catalog__BaseUrl=http://erp_api:8080`; із Stage 32 Крок 3 володіє окремою БД `erp_inventory` (init-скрипт кроку 1 / ручне створення для існуючих томів). Prometheus скрапить його `/metrics` як job `erp_inventory`.
- **erp_frontend** — `http://localhost:4300`: nginx, що віддає зібраний SPA (history-fallback Angular) із same-origin reverse-proxy `/api` → `erp_gateway:8080` (cutover Stage 32 Крок 5 — шлюз маршрутилізує warehouses/stocks до Inventory-сервісу, решту — до моноліту), тож CORS ніколи не задіяний. Runtime-базу API ін'єктується у `config.js` із `ERP_API_URL=/api` на старті контейнера; host-запуск `npm start` лишає `4200`.
- **Prometheus** — `http://localhost:9090`: скрапить `erp_api:8080/metrics`, `erp_gateway:8080/metrics`, `erp_inventory:8080/metrics` (анонімні ендпоінти) та метрики черг/DLQ RabbitMQ через `erp_rabbitmq:15692` (плагін `rabbitmq_prometheus`, увімкнений wrapper-образом `docker/rabbitmq/Dockerfile`; лише internal) мережею compose, а також PostgreSQL через `postgres_exporter` (внутрішній порт `9187`, без публікації на хост). Конфігурація збору: `prometheus/prometheus.yml`, інтервал 15 с.
- **Grafana** — `http://localhost:3000`: вхід `admin` / `erp_grafana_dev` (dev-фолбек — перевизначте змінною середовища `GRAFANA_ADMIN_PASSWORD` або файлом `.env`; реєстрація вимкнена). Джерело даних Prometheus і дашборд «ERP Monitoring» (HTTP-трафік, runtime .NET, PostgreSQL) provisioning-яться автоматично з `grafana/provisioning/`.
- **RabbitMQ** (Stage 30 Крок 1) — `http://localhost:15672` (Management UI): вхід `erp` / `erp_dev_password` (dev-фолбек — перевизначте змінною `RABBITMQ_PASSWORD` або файлом `.env`; див. `.env.example`). AMQP на хост-порті `5672`. Під'єднання MassTransit реалізовано (Етап 30, Кроки 3–6): `ERP.Messaging` запускає шину згідно з `Messaging:Mode` — дефолтний `InProcess` (і kill-switch `RabbitMq:Enabled`) лишає MediatR-only потік недоторканим, а `Dual`/`Broker` додають публікацію/споживання через RabbitMQ поверх журналу Stage 23 outbox; моніторинг черг/DLQ та recovery dead-letter — лише Admin (`/api/core/messaging/*`, Крок 7). Примітка (Етап 31, Крок 2): синхронізація статусу оплати замовлення вимагає `Dual`/`Broker` — в дефолтному `InProcess` події `InvoicePaid`/`InvoiceVoided` journal-яться в outbox, але не доставляються консьюмерам Sales (контейнерний стек працює в `Dual`). Скидання даних лише брокера: `docker compose down rabbitmq`, `docker volume rm modularerp_rabbitmqdata`, `docker compose up -d rabbitmq`; `docker compose down -v` скидає всі volume (PostgreSQL, RabbitMQ, Grafana і Prometheus включно).
- Health-ендпоінти API (`/health`, `/health/ready`, `/health/live` — Admin/Manager) та `/metrics` (анонімний) задокументовані з прикладами в `ERP.API.http`.
- **Reconciliation після cutover (Stage 32 Крок 5, тимчасово)** — `scripts/reconcile-inventory-cutover.ps1` порівнює живі залишки в `erp_inventory` з проєкцією Analytics `StockLevelReadModels` (розбіжність для пари з активністю запасів у межах гравітаційного вікна `-LagSeconds` — очікуване відставання проєкції; «визрілі» пари класифікуються як дрейф), перевіряє, що стара схема `modulo_erp_db.inventory` не отримує нових рядків після `-CutoverAt`, показує outbox lag сервісу та глибину черг/DLQ RabbitMQ через Management API (`-SkipRabbit` пропускає перевірки брокера). Exit-код `0` = healthy, `1` = розбіжність — під'єднайте до алерта/Task Scheduler на період стабілізації. Приклад: `./scripts/reconcile-inventory-cutover.ps1 -CutoverAt "2026-12-31T00:00:00Z"`. Файл мусить лишитись з UTF-8 BOM (Windows PowerShell 5.1).

### 8. CI: GitHub Actions (Stage 29 Крок 4)

`.github/workflows/ci.yml` виконується на push і pull_request до `master` (дефолтна гілка репозиторію): `build` (`dotnet build` + `ng build`), `test` (швидкі metadata-only правила `ERP.ArchitectureTests` йдуть першими — Stage 31 Крок 5 — потім `dotnet test`, де інтеграційні тести піднімають власний PostgreSQL через Testcontainers — і `ng test`), та `docker-build` (образи API, gateway, Inventory-сервісу і frontend, лише збірка — без пушу в registry). Секрети GitHub не потрібні: тести автономні, а dev-фолбеки compose (пароль БД, `JWT_SECRET`, адмін Grafana) — свідомі не-секрети.

## Довідник API

Базова URL-адреса: `http://localhost:5001`

Із Stage 31 Крок 6 маршрути версійовані: канонічний префікс — `/api/v1/...`, а сумісний аліас `/api/...` (яким користуються таблиця нижче, `ERP.API.http`, Angular-застосунок і nginx-прокси) переписується на канонічний перед маршрутизацією — це аліас перехідного періоду, доки gateway Stage 32+ не почне маршрутизувати за префіксом. Запит також може нести заголовок `X-Correlation-Id` (наданий клієнтом/gateway або згенерований); він ехо-иться у відповідь і проходить далі у логи та інтеграційні події. Карта «маршрут → майбутній сервіс»: `Docs/Architecture/Api-Route-Ownership.md`.

| Метод | Ендпоінт | Авторизація | Опис |
|---|---|---|---|
| POST | `/api/auth/register` | — | `{ firstName, lastName, email, password, role }` (імена обов'язкові; `role`: 0=Admin, 1=Manager, 2=WarehouseWorker) → `202 { firstName, lastName, email, role, status }` **без токена**; створює користувача `PendingApproval` (хеш BCrypt), email має бути унікальним |
| POST | `/api/auth/login` | — | `{ email, password }` → `{ token, firstName, lastName, email, role }`; `403`, поки акаунт у стані `PendingApproval` або `Blocked` (українське повідомлення) |
| GET | `/api/warehouses` | Admin, Manager | Список складів |
| GET | `/api/warehouses/{id}` | Admin, Manager | Склад за id |
| POST | `/api/warehouses` | Admin, Manager | Створити склад (валідація: назва 3–100 символів) |
| PUT | `/api/warehouses/{id}` | Admin, Manager | Оновити склад |
| DELETE | `/api/warehouses/{id}` | Admin, Manager | Видалити склад (заблоковано, поки на нього посилаються рядки запасів) |
| GET | `/api/stocks/{warehouseId}` | Admin, Manager, WarehouseWorker | Рядки запасів з `analytics."StockLevelReadModels"` (знімкові назви/коди товарів); 404 для невідомого складу |
| POST | `/api/stocks/adjust` | Admin, Manager, WarehouseWorker | `{ warehouseId, itemId, quantity }` — створює рядок або коригує кількість (кількість ≥ 0); пише рядок журналу Inbound/Outbound |
| POST | `/api/stocks/transfer` | Admin, Manager | Перемістити кількість між складами; пише рядок журналу Transfer |
| GET | `/api/stocks/movements` | будь-який автентифікований | Журнал запасів з read-моделей `analytics` (з пагінацією; фільтри `warehouseId`/`type`/`fromDate`/`toDate`, найновіші першими; переміщення збігається за будь-якою ногою) |
| GET | `/api/stocks/movements/export?format=xlsx\|csv` | Admin, Manager, WarehouseWorker | Експорт журналу як .xlsx (EPPlus) або CSV (UTF-8 BOM, `;`-роздільник) з тими самими фільтрами `warehouseId`/`type`/`fromDate`/`toDate` (пагінація ігнорується, найновіші першими); невідомий або відсутній `format` → 400 |
| POST | `/api/orders` | будь-який автентифікований | `{ warehouseId, customerId, redeemPoints, items: [{ itemId, quantity }], shippingProviderId?, deliveryCost? }` → 201 з підсумками; клієнт має існувати й бути Active (404 невідомий, 400 заблокований/неактивний); знімок імені/телефону та розбивка ціни беруться з `ICustomerDirectory`, ціни фіксуються історично, запас зменшується через подію (409 при недостатньому запасі, замовлення відкочується). Опціональний префілд доставки (Етап 28) валідується лише коли надіслано (`shippingProviderId > 0`, `deliveryCost ≥ 0`) і може пізніше перезаписатися ТТН |
| GET | `/api/orders` | будь-який автентифікований | Історія замовлень (скасовані видимі типово + фільтр статусу; включає товари); необов'язковий фільтр `?customerId=` для картки клієнта |
| GET | `/api/orders/{id}` | будь-який автентифікований | Деталі замовлення за id |
| PATCH | `/api/orders/{id}/status` | Admin, Manager | Перехід статусу (Paid→Cancelled повертає запас + встановлює прапорець повернення коштів, Shipped→Cancelled заборонено → 409) |
| GET | `/api/items` | будь-який автентифікований | Каталог для конструктора замовлень (id, code, name, basePrice) |
| POST | `/api/items` | будь-який автентифікований | Створити товар каталогу (швидке створення з модального вікна складу) |
| GET | `/api/analytics/summary` | будь-який автентифікований | KPI дашборда з read-моделей `analytics`: кількість товарів, кількість складів, активні замовлення цього місяця |
| GET | `/api/analytics/low-stock?threshold=5` | будь-який автентифікований | Позиції з `quantity <= threshold` (типово 5), від найтонших, з read-моделей `analytics` |
| GET | `/api/analytics/sales-dynamics?from=&to=&groupBy=day` | будь-який автентифікований | Кількість замовлень + виручка на UTC-день (`groupBy=day`, типово) або місячний бакет; скасовані замовлення виключені; типово — поточний місяць; `to` лише з датою охоплює весь день; зворотний діапазон → 400 |
| GET | `/api/analytics/orders-by-warehouse?from=&to=` | будь-який автентифікований | Кількість замовлень + виручка на склад з read-моделей `analytics`, за спаданням кількості; склади без замовлень пропускаються |
| GET | `/api/analytics/read-models/status` | Admin | Лічильники на проєкцію, `IsInitialized`, `LastSuccessAt`, `LastError`, відставання руху та `IsHealthy` |
| POST | `/api/analytics/read-models/rebuild` | Admin | Перебудувати всі проєкції (тіло `null`) або `{ "projections": ["StockLevels", "StockMovements"] }`; порядок за залежностями, ідемпотентно, 409 поки rebuild виконується |
| POST | `/api/analytics/read-models/reconcile` | Admin | Порівняти кожну проєкцію з джерелом, виправити відсутні/застарілі рядки й видалити осиротілі рядки читання без запису у вихідні схеми |
| GET | `/api/core/outbox?processed=&page=&pageSize=` | Admin | Рядки outbox з пагінацією, найновіші першими (фільтр `processed=true/false`; `pageSize` ≤ 100): тип, похідний статус, часові позначки, повтори, помилка й payload |
| GET | `/api/core/outbox/status` | Admin | Лічильники `pending` / `failed` / `processed` та `lastProcessedAt` |
| POST | `/api/core/outbox/{id}/retry` | Admin | Повернути один рядок у чергу (очищає `ProcessedAt`/`Error`/`Retries`); повторна обробка обробленого рядка безпечна, бо споживачі ідемпотентні; 404 для невідомого id |
| POST | `/api/core/outbox/process-now` | Admin | Негайно виконати один цикл `OutboxProcessor`; повертає `attempted` |
| DELETE | `/api/core/outbox/processed?olderThanDays=7` | Admin | Видалити оброблені рядки, старші за N днів (`0` = усі; від'ємне → 400) |
| GET | `/api/users?search=&status=&role=&page=&pageSize=` | Admin | Акаунти з пагінацією, найновіші першими (`{ items, totalCount, page, pageSize }`); `search` збігається з email/ім'ям/прізвищем; числові фільтри `status` (0 Active, 1 PendingApproval, 2 Blocked) і `role` (0 Admin, 1 Manager, 2 WarehouseWorker) |
| GET | `/api/users/{id}` | Admin | Деталі акаунта; 404, коли id не існує |
| PATCH | `/api/users/{id}/activate` | Admin | Затвердити очікуючий акаунт (`PendingApproval → Active`) |
| PATCH | `/api/users/{id}/block` | Admin | Заблокувати активний або очікуючий акаунт; блокування самого себе → 400 |
| PATCH | `/api/users/{id}/unblock` | Admin | Відновити заблокований акаунт (`Blocked → Active`) |
| PATCH | `/api/users/{id}/role` | Admin | `{ role }`; зміна власної ролі → 400 |
| PATCH | `/api/users/{id}/status` | Admin | `{ status }` — уніфікований сетер для адмін-таблиці (`Active` активує або розблоковує, `Blocked` блокує) |
| GET | `/api/finance/invoices` | Admin,Manager | Список рахунків (фільтри: status, from, to, page, pageSize) |
| GET | `/api/finance/invoices/{id}` | Admin,Manager | Деталі рахунку |
| GET | `/api/finance/invoices/{id}/items` | Admin,Manager | Рядки рахунку |
| GET | `/api/finance/invoices/{id}/pdf` | Admin,Manager | Завантажити рахунок як PDF (QuestPDF, український A4); 404 для невідомого рахунку |
| PATCH | `/api/finance/invoices/{id}/status` | Admin,Manager | Змінити статус (Issued → Paid \| Void); відповідь несе `paymentSyncPending: true` при реальному переході — статус оплати замовлення синхронізується асинхронно через події `InvoicePaid`/`InvoiceVoided` (ADR 0003), тому синхронне оновлення замовлення не гарантується; синхронізація працює лише в режимах `Dual`/`Broker` (InProcess подію journal-ить, але не доставляє). Sales застосовує факт і републікує `PaymentStatusChangedIntegrationEvent` (опублікований факт — поки без споживача) |
| POST | `/api/finance/invoices/sync` | Admin,Manager | Згенерувати відсутні рахунки з власної проєкції Finance `CommittedOrders` (Етап 31, Крок 2 — більше не читає `sales."Orders"`) |
| GET | `/api/finance/transactions` | Admin,Manager | Список фінансових транзакцій (фільтри: type, category, from, to, page, pageSize) |
| POST | `/api/finance/transactions` | Admin,Manager | Ручна транзакція доходу/витрати |
| GET | `/api/finance/transactions/{id}` | Admin,Manager | Деталі транзакції |
| GET | `/api/finance/summary` | Admin,Manager | Підсумок за період: дохід, витрати, чистий прибуток, рахунки issued/paid/unpaid |
| GET | `/api/finance/rates` | Admin,Manager | Список курсів валют (валюта, курс, дата набрання чинності) |
| GET | `/api/finance/rates/{currencyCode}` | Admin,Manager | Курс валюти на дату |
| POST | `/api/finance/rates/refresh` | Admin,Manager | Оновити курси з НБУ |
| GET | `/api/purchasing/suppliers` | Admin,Manager | Постачальники (фільтри: `query`, `active`, `page`, `pageSize`); неактивні рядки — soft-deleted, ніколи не видаляються |
| GET | `/api/purchasing/suppliers/{id}` | Admin,Manager | Деталі постачальника, з'єднані з каталогом (включає неактивні цінові рядки, активні першими) |
| POST | `/api/purchasing/suppliers` | Admin,Manager | Створити постачальника (`code` зберігається у верхньому регістрі, унікальний без урахування регістру; `currency` зі списку підтримуваних) |
| PUT | `/api/purchasing/suppliers/{id}` | Admin,Manager | Оновити умови постачальника; зміна валюти каскадно застосовується до його цінових рядків |
| DELETE | `/api/purchasing/suppliers/{id}` | Admin,Manager | Soft delete: `IsActive=false` (також деактивує цінові рядки), історія зберігається |
| GET | `/api/purchasing/suppliers/{id}/items` | Admin,Manager | Прайс-лист постачальника (включає неактивні рядки) |
| PUT | `/api/purchasing/suppliers/{id}/items/{itemId}` | Admin,Manager | Upsert цінового рядка `{ unitCost, minOrderQuantity, leadTimeDays? }` (валюта успадкована) |
| DELETE | `/api/purchasing/suppliers/{id}/items/{itemId}` | Admin,Manager | Деактивувати ціновий рядок |
| GET | `/api/purchasing/orders` | Admin,Manager | Замовлення на закупівлю (фільтри: `status`, `supplierId`, `warehouseId`, `fromDate`, `toDate`, `page`, `pageSize`) |
| GET | `/api/purchasing/orders/{id}` | Admin,Manager | Деталі замовлення зі знімками рядків і часовими позначками |
| POST | `/api/purchasing/orders` | Admin,Manager | Створити `Draft`-замовлення `{ supplierId, warehouseId, expectedDeliveryDate?, notes, items: [{ itemId, quantity, unitCost? }] }`; відсутній `unitCost` бере активну ціну (400, якщо її немає) |
| PUT | `/api/purchasing/orders/{id}` | Admin,Manager | Оновити `Draft`-замовлення (той самий payload; не-Draft → 409) |
| POST | `/api/purchasing/orders/{id}/order` | Admin,Manager | `Draft → Ordered` |
| POST | `/api/purchasing/orders/{id}/cancel` | Admin,Manager | `Draft`/`Ordered → Cancelled` (Received скасувати неможливо) |
| POST | `/api/purchasing/orders/{id}/receive` | Admin,Manager | `Ordered → Received`, потім публікує `PurchaseOrderReceivedEvent` (Inventory пише Inbound-рухи; повторні виклики нічого не роблять) |
| POST | `/api/purchasing/orders/{id}/repost` | Admin | Повторно опублікувати подію надходження для замовлення в стані `Received`; обробник Inventory пропускає вже проведені документи (`PO-{id}`) |
| GET | `/api/purchasing/reorder-rules` | Admin,Manager | Правила поповнення (без пагінації; фільтри: `active`, `warehouseId`, `supplierId`) |
| POST | `/api/purchasing/reorder-rules` | Admin,Manager | Створити правило `{ warehouseId, itemId, supplierId, minQuantity, targetQuantity, isActive }` (унікальна пара склад+товар; `targetQuantity` має перевищувати `minQuantity`) |
| PUT | `/api/purchasing/reorder-rules/{id}` | Admin,Manager | Оновити правило; `isActive: true` реактивує soft-deleted правило |
| DELETE | `/api/purchasing/reorder-rules/{id}` | Admin,Manager | Деактивувати правило (рядок зберігається для унікальної пари) |
| GET | `/api/purchasing/reorder/suggestions` | Admin,Manager | Оцінка на правило: поточний запас, поріг, запропонована кількість, ціна та `skipReason`, коли згенерувати неможливо |
| POST | `/api/purchasing/reorder/generate` | Admin,Manager | Створити `Draft`-замовлення для кожного спрацьованого правила, згруповані за постачальником+складом (ідемпотентно, поки замовлення відкрите) |
| POST | `/api/delivery/shipments` | Admin,Manager | Створити ТТН для Paid замовлення `{ orderId, providerId, senderCity, recipientCity, recipientAddress, recipientName?, recipientPhone, weightKg, cost, comment? }`; одна відправлення на замовлення (повтор → 409), збій перевізника → 502, невідоме замовлення/перевізник → 404/400; після коміту публікує факт `ShipmentSynced` — бік Sales застосовує дзеркало трекінгу (eventual consistency, Stage 31 Крок 4) |
| GET | `/api/delivery/shipments?orderId=&providerId=&status=&page=&pageSize=` | Admin,Manager | Пагінований список відправлень, найновіші першими (`ShipmentStatus`: 0 Created, 1 InTransit, 2 Delivered, 3 Exception, 4 Cancelled) |
| GET | `/api/delivery/shipments/{id}` | Admin,Manager | Деталі відправлення з історією трекінгу лише з дописуванням; 404 для невідомого |
| POST | `/api/delivery/shipments/{id}/sync` | Admin,Manager | Опитати перевізника, дописати рядок трекінгу й опублікувати факт дзеркала `ShipmentSynced`; на Delivered публікує `ShipmentDelivered` — Sales застосовує перехід у `Shipped` (збій публікації ніколи не ламає sync, best-effort; Stage 31 Крок 4) |
| POST | `/api/delivery/sync-all` | Admin,Manager | Пройти всіми відправленнями, що чекають на відповідь перевізника → `{ syncedCount }`; збої окремих відправлень пропускаються |
| GET | `/api/delivery/providers` | Admin,Manager | Реєстр перевізників (id, code, name, apiUrl, isActive, hasApiKey — ключі ніколи не віддаються) |
| GET | `/api/fiscal/receipts?orderId=&provider=&status=&page=&pageSize=` | Admin | Пагінований список чеків ПРРО (`FiscalReceiptStatus`: 0 Sent, 1 Failed, 2 Acknowledged; `FiscalProvider`: 0 Checkbox, 1 Вчасно.Каса) |
| GET | `/api/fiscal/receipts/{id}` | Admin | Деталі чека; 404 для невідомого |
| POST | `/api/fiscal/receipts/{id}/reissue` | Admin | Повторити `Failed` чек через його записаного постачальника; повторна відмова відповідає 200 з оновленим рядком `Failed`, повторна відправка `Sent`/`Acknowledged` → 400 |
| GET | `/api/crm/customers` | будь-який автентифікований | Пошук клієнтів (`query`, `status`, `tier`, `rfmSegment`, `sortBy`=`name\|ltv\|lastOrder\|created`, `desc`, пагінація) — відкрито всім автентифікованим для пікера Sales |
| GET | `/api/crm/customers/{id}` | будь-який автентифікований | Картка клієнта: метрики, RFM, баланс/рівень лояльності |
| POST | `/api/crm/customers` | Admin,Manager | Створити клієнта (телефон нормалізується до `+380XXXXXXXXX`, email у нижньому регістрі; дубль телефону/email → 409); створює акаунт лояльності Bronze |
| PUT | `/api/crm/customers/{id}` | Admin,Manager | Оновити контактні дані (той самий захист від дублів) |
| PATCH | `/api/crm/customers/{id}/status` | Admin,Manager | `Active`/`Inactive`/`Blocked`; заблоковані/неактивні клієнти не можуть замовляти, історія зберігається |
| GET | `/api/crm/customers/{id}/interactions` | будь-який автентифікований | Таймлайн взаємодій, найновіші першими |
| POST | `/api/crm/customers/{id}/interactions` | Admin,Manager | Додати взаємодію (автор береться з JWT; майбутні дати відхиляються) |
| GET | `/api/crm/customers/{id}/loyalty` | будь-який автентифікований | Акаунт лояльності + леджер лише з дописуванням (найновіші першими) |
| POST | `/api/crm/customers/{id}/quote` | будь-який автентифікований | `{ subtotal, redeemPoints }` → розбивка знижки + балів; **read-only** живий перегляд для форми замовлення |
| POST | `/api/crm/customers/{id}/points/adjust` | Admin | `{ points, reason }` (зі знаком) → новий баланс + рядок леджера; дебет нижче нуля → 400 |
| POST | `/api/crm/customers/recalculate-metrics` | Admin | Перерахувати LTV/RFM/рівень для кожного клієнта; повертає `{ customersUpdated }` |
| POST | `/api/crm/customers/{id}/recalculate-metrics` | Admin | Перерахувати метрики одного клієнта; 204, або 404 для невідомого id |
| POST | `/api/crm/customers/reconcile` | Admin | Відновити `crm."CustomerOrders"` через replay журналу Stage 23 (без читання `sales."Orders"` з Stage 31 Крок 4), перерахувати метрики, повідомити про розбіжності леджера без їх переписування |
| GET | `/api/crm/discount-rules` | Admin,Manager | Усі правила знижок, спочатку з найвищим пріоритетом |
| POST | `/api/crm/discount-rules` | Admin | Створити правило (`Percent`/`Fixed`, необов'язковий рівень/сегмент/мінімальна сума/вікно дії, пріоритет) |
| PUT | `/api/crm/discount-rules/{id}` | Admin | Оновити правило (включно з реактивацією) |
| DELETE | `/api/crm/discount-rules/{id}` | Admin | Soft delete (`IsActive=false`); замовлення зберігають знімок застосованого правила |
| GET | `/api/crm/loyalty/tiers` | будь-який автентифікований | Каталог рівнів: ключ, українська назва, поріг LTV, базова знижка |
| GET | `/api/profile/me` | будь-який автентифікований | Поточний профіль користувача (`email`, `firstName`, `lastName`, числовий `role`, `createdAt`) |
| PUT | `/api/profile/update-info` | будь-який автентифікований | `{ firstName, lastName, email, currentPassword? }` → оновлений профіль; імена обов'язкові; `currentPassword` обов'язковий лише при зміні email (перевіряється до перевірки унікальності) |
| POST | `/api/profile/change-password` | будь-який автентифікований | `{ currentPassword, newPassword, confirmNewPassword }` → 200; помилка валідації з ключем `CurrentPassword`, коли старий пароль неправильний; новий пароль ≥ 8 символів із цифрою та спецсимволом |

Типовий smoke-потік у Swagger: `register` → активувати акаунт `PendingApproval` у базі → `login` (скопіювати токен) → Authorize → `POST /api/warehouses` → `POST /api/stocks/adjust` → `GET /api/stocks/{warehouseId}` → `POST /api/orders` → `GET /api/orders`. `scripts/seed-test-items.sql` може засіяти тестові товари каталогу. Для закупівель продовжте: `POST /api/purchasing/suppliers` → `PUT /api/purchasing/suppliers/{id}/items/{itemId}` → `POST /api/purchasing/orders` → `.../order` → `.../receive` → `GET /api/stocks/movements`. Для CRM продовжте: `POST /api/crm/customers` → `POST /api/crm/customers/{id}/quote` → `POST /api/orders` з `customerId`/`redeemPoints` → `GET /api/orders?customerId=` → `POST /api/crm/customers/{id}/points/adjust` (Admin) → `POST /api/crm/discount-rules` (Admin). Для сторони читання завершіть: `GET /api/analytics/summary` → `GET /api/analytics/sales-dynamics?groupBy=month` → `GET /api/analytics/orders-by-warehouse` → `GET /api/analytics/read-models/status` (Admin) → `POST /api/analytics/read-models/reconcile` (Admin), якщо `IsHealthy` дорівнює false. Для Admin UI затвердіть очікуючий акаунт через `PATCH /api/users/{id}/activate`, перегляньте `GET /api/users?status=1&page=1&pageSize=20`, потім відкрийте `/admin/users` і `/admin/outbox` (`POST /api/core/outbox/process-now` негайно запускає цикл публікації). Для файлової генерації завершіть: `GET /api/finance/invoices/{id}/pdf` (Admin) та `GET /api/stocks/movements/export?format=xlsx`. Для доставки та фіскалізації продовжте: `PATCH /api/orders/{id}/status` (→ Paid) → `POST /api/delivery/shipments` → `POST /api/delivery/shipments/{id}/sync` → `GET /api/delivery/shipments/{id}` (Admin/Manager), і перевірте автоматично виписаний чек через `GET /api/fiscal/receipts` → `POST /api/fiscal/receipts/{id}/reissue` для `Failed` (Admin).

## Примітки щодо конфігурації

- Порти бекенду: шлюз (`ERP.Gateway/Properties/launchSettings.json`) http `5001`, https `7001`; моноліт (`ERP.API/Properties/launchSettings.json`) http `5100` (https-профіль також `https://localhost:7100`); винесений Inventory-сервіс (`ERP.Services.Inventory/Properties/launchSettings.json`) — `5101` (Stage 32 Крок 2). Фронтенд `ApiService` звертається до шлюзу (`https://localhost:7001/api`). Compose (cutover Stage 32 Крок 5): `erp_gateway` опубліковано на `127.0.0.1:5010` (публічний вхід), `erp_api` — лише internal, `erp_inventory` опубліковано на `127.0.0.1:5101` для прямого зондування — host-запуск Inventory на `5101` і compose-контейнер не можуть працювати одночасно.
- Винесений Inventory-сервіс (Stage 32 Крок 2): ділить user-secrets сховище з `ERP.API` (`JwtSettings:Secret` ≥ 32 байт, `DatabaseSettings:Password` — fail-fast на старті), потребує `ConnectionStrings:Inventory`, `Catalog:BaseUrl` (моноліт — для назв/кодів товарів) та інтеграційну шину — `Messaging:Mode` ≠ `InProcess` + `RabbitMq:Enabled` (інакше startup-кидок; `RabbitMq:ServiceName=erp-inventory` тримає його черги окремими від монолітного `erp-api`). Із Stage 32 Крок 3 моноліт і сервіс ділять окрему БД `erp_inventory` (`ConnectionStrings:Inventory`, fail-fast у `DbContextExtension`); стара схема `modulo_erp_db.inventory` лишається до Stage 33/38 (безпека відкату) і має припинити отримувати записи.
- DI організовано через методи-розширення (`ConfigureDbContext`, `ConfigureSwagger`, `ConfigureIdentity`, `ConfigureInventory`, `ConfigureSales`, `ConfigureCatalog`, `ConfigureAnalytics`, `ConfigureFinance`, `ConfigureDelivery`, `ConfigurePurchasing`, `ConfigureCrm`, `ConfigureMediatR`) + глобальний `ExceptionHandlingMiddleware` (мапить `InsufficientStockException` → 409, `InvalidOrderStatusTransitionException` → 409, `DuplicateResourceException` → 409, `OperationInProgressException` → 409, `DeliveryApiException` → 502, `KeyNotFoundException` → 404, `InvalidOperationException` → 400).
- Сторона читання Analytics (Етап 22): `Analytics:ProjectionMode` — це `Background` (обмежена черга + `ReadModelProjectionWorker` + сканування журналу `MovementPollSeconds`) або `Inline` (проєкція на шляху запиту; використовується в тестах). `Analytics:AutoBackfill` перебудовує неініціалізовані проєкції під час старту і типово `false`. `Analytics:RebuildBatchSize` (500) задає розмір сторінки перебудови. Rebuild утримує singleton-шлюз і повертає 409, поки виконується інший.
- Потік подій Purchasing: `PurchaseOrderReceivedEvent` публікується **після** фіксації надходження, тож збій Inventory логується, а не повертається — `POST /api/purchasing/orders/{id}/repost` (Admin) є шляхом відновлення, а `StockMovement.Reference = "PO-{id}"` разом із фільтрованим унікальним індексом `(Reference, ItemId)` роблять повторні проведення ідемпотентними. Фоновий воркер автопоповнення зареєстрований, але нічого не робить, якщо `Purchasing:AutoReorderEnabled` не `true`.
- Потік подій CRM: `OrderCreatedEvent` споживається Inventory всередині транзакції Sales (запас); CRM слухає **посткомітні** `OrderCommittedEvent` (проєктує замовлення, резервує котирувані бали, нараховує `floor(total/100) × PointsPerHundred`, перераховує LTV/RFM/рівень) і `OrderStatusChangedCommittedEvent` (`→ Paid/Shipped` фіксує виручку й нараховує один раз, `→ Cancelled` відновлює/сторнує бали). Збої обробників логуються, ніколи не повертаються в Sales; `POST /api/crm/customers/reconcile` відновлює проєкцію через replay журналу Stage 23 (Stage 31 Крок 4 — без читання `sales."Orders"`), а `CrmMetricsBackgroundService` оновлює старіючі RFM-сегменти кожні `Crm:SegmentRefreshHours` (24), коли `Crm:SegmentRefreshEnabled` дорівнює `true` (тести тримають його вимкненим). Ендпоінт котирування (`POST /api/crm/customers/{id}/quote`) лише для читання: обмежує бали до `min(balance, 20 % of subtotal, subtotal − discount)` і нічого не пише.
- Інтеграції з перевізниками/ПРРО (Етап 28): `Delivery:<Carrier>:BaseUrl/ApiKey/TimeoutSeconds` (Carrier = `NovaPoshta`/`Ukrposhta`) і `Fiscal:<Provider>:BaseUrl/ApiKey/TimeoutSeconds` + `Fiscal:ActiveProvider` (`Checkbox`/`VchasnoCasa`) беруться з конфігурації — встановлюйте ключі через `dotnet user-secrets`, ніколи не комітьте їх; `appsettings.json` постачається з порожніми заглушками. Рядки перевізників у БД можуть перевизначати `ApiUrl`/`ApiKey` для кожного перевізника, але конфігурація — джерело істини. Збої перевізника мапляться в `DeliveryApiException` → 502; `FiscalApiException` лишається внутрішнім (рядок чека стає `Failed`). Тести проходять проти loopback-стабів `HttpListener`, тож справжніх викликів перевізників/ПРРО ніколи не відбувається. Для ручного прогону без реальних ключів `scripts/e2e-stub-server.mjs` заміщає обидва API — див. крок 2 вище.
- Tailwind v4: без `tailwind.config.js`; виявлення автоматичне, стилі через `@import "tailwindcss"` у `src/styles.css` і `@tailwindcss/postcss` у `.postcssrc.json`.
- DateTimes, що перетинають межу API, мають бути UTC (`timestamptz`): бекенд нормалізує через `EnsureUtc`, фронтенд надсилає UTC ISO з `Z` (Npgsql відхиляє значення виду `Unspecified` з HTTP 500).
- Нові міграції треба застосовувати до dev-бази вручну (`dotnet ef database update ...`); `AnalyticsDbContext` виконується останнім, після кожної вихідної схеми. Інтеграційні тести мігрують свій одноразовий контейнер, тож вони **не** зловлять відсутню міграцію dev-бази (симптом: HTTP 500 `42703: column ... does not exist`).
- Особливості тестового середовища: зупиніть застарілий процес `ERP.API` перед `dotnet test` (він блокує DLL і ламає збірку); застарілі 401 або застарілі ліниві чанки виправляються перезапуском бекенду + жорстким оновленням. Інтеграційні тести ділять один контейнер Testcontainers PostgreSQL — ізолюйте рядки унікальними префіксами й перевіряйте дельти; `TestFixture` встановлює `Analytics:ProjectionMode=Inline`, щоб GET після POST бачив проєкцію.
- Угоди фронтенду: OnPush + signals + `inject()`, `ApiService` замість сирого `HttpClient`, camelCase TS, що дзеркалить C# DTOs, українські UI/повідомлення, `withComponentInputBinding()`, spec-файли поруч із новими файлами.

## Додавання нового модуля (посібник розробника)

Приклад: додавання `ERP.Modules.Crm` для клієнтів і лояльності (Етап 21 у `Docs/Stages`).

### Бекенд

1. **Створіть каркас проєкту** (ті самі пакети, що й інші модулі: EF Core 10.0.12, `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.3, MediatR 14.2.0):
   ```bash
   dotnet new classlib -o ERP.Modules.Crm
   dotnet sln add ERP.Modules.Crm/ERP.Modules.Crm.csproj
   dotnet add ERP.Modules.Crm/ERP.Modules.Crm.csproj reference ERP.Core/ERP.Core.csproj
   ```
2. **DbContext + сутності.** Створіть `CrmDbContext : DbContext` з `HasDefaultSchema("crm")`, сутності + конфігурації Fluent API (обмеження довжини, унікальні індекси, `numeric(10,2)` для грошей — повторіть `OrderConfiguration`). Тримайте **PascalCase-ідентифікатори в лапках** (`crm."Customers"`), як в інших схемах. Міжмодульні посилання лишаються **логічними** (прості `ItemId`/`OrderId` як int, без FK-обмежень) — модулі спілкуються через події, а не join'и.
3. **Зареєструйте контекст** у `ERP.API/Extensions/DbContextExtension.cs` (той самий шаблон рядка підключення + `DatabaseSettings:Password`) і додайте `CrmExtension.ConfigureCrm()` для сервісів, викликаний з `Program.cs`.
4. **Мігруйте** (міграції на модуль, як Core/Inventory/Sales/Finance/Purchasing):
   ```bash
   dotnet ef migrations add InitialCrm --context CrmDbContext --project ERP.Modules.Crm --startup-project ERP.API --output-dir Data/Migrations
   dotnet ef database update --context CrmDbContext --project ERP.Modules.Crm --startup-project ERP.API
   ```
5. **Підпишіться на наявні події.** Щоб нараховувати бали лояльності на кожен зафіксований продаж, додайте `EventHandlers/CustomerLoyaltyHandler.cs`, що реалізує `INotificationHandler<OrderCommittedEvent>` (MediatR) — посткомітні події є правильним хуком для побічних ефектів, які не мають відкочувати продаж. Додайте клас `AssemblyMarker` у корінь проєкту й включіть його збірку в `ConfigureMediatR()` — обробник виявиться автоматично, без змін у коді Sales. Щоб публікувати власні події, додайте незмінний запис у `ERP.Core/Events` і `Publish` його всередині транзакції (збій обробника відкочує публікатора, як у Sales) або після фіксації, якщо побічний ефект best-effort (як у Finance/Purchasing). Кожна подія автоматично логується аудитом (рядки `[Audit]`, Етап 12.1).
6. **Контролер + валідація.** Додайте, наприклад, `CustomersController` (`[Authorize(Roles = "Admin,Manager")]`), валідатори FluentValidation, зареєстровані через `AddValidatorsFromAssemblyContaining`, доменні помилки як винятки, змаплені в `ExceptionHandlingMiddleware` (додайте `switch`-гілку, якщо вводите новий тип винятку — див. `InsufficientStockException` → 409).
7. **Тестуйте.** Додайте HTTP-тести в `ERP.IntegrationTests` (та сама колекція ділить одноразовий контейнер PostgreSQL): seed → дія → перевірка рядків, з унікальним префіксом `CUS-{tag}`. Запустіть `dotnet test ERP.IntegrationTests`.

### Фронтенд

1. **Створіть каркас** (пласкі назви, standalone):
   ```bash
   cd erp-frontend
   npx ng g c features/crm/pages/customer-list --standalone
   npx ng g s features/crm/services/crm
   ```
2. **Моделі + сервіс.** `features/crm/models/crm.models.ts`, що дзеркалить бекенд DTOs (camelCase, числові enum — спершу перевірте `JsonStringEnumConverter`). Сервіс через `inject(ApiService)`, ніколи сирий `HttpClient`.
3. **Лінивий маршрут.** `features/crm/crm.routes.ts` з українськими `title`, підключений у `app.routes.ts` під `AppLayout` за `authGuard` через `loadChildren`. Переконайтеся, що лінивий чанк з'являється у виводі `npx ng build`.
4. **Меню.** Додайте посилання + emoji у `layout/sidebar/sidebar.html` (див. `💰 Продажі`).
5. **Форми.** Типізовані форми `FormBuilder`, `UiInput`/`UiButton`, рядки `FormArray`, відстежувані за `$index` (ніколи за ідентичністю об'єкта — див. виправлення NG0956 у 11.x). Необроблені помилки автоматично показуються як тости через `GlobalErrorHandler`; додайте inline-сигнали `saveError`/`loadError` для очікуваних збоїв.
6. **Тестуйте.** Розташовані поруч `*.spec.ts`-заглушки (сервіси замокані через `of(...)`), `npx ng test` лишається зеленим.

## Дорожня карта (ще не реалізовано)

- **Міграція на мікросервіси (Етапи 30–38):** див. `Docs/Stages/Microservices-Migration-Roadmap.md` — RabbitMQ + MassTransit, database-per-service, API-шлюз, сага замовлення, Docker Compose, Kubernetes, спостережуваність/безпека, перехід і виведення моноліту з експлуатації
- Ідеї розширення (CRM, HR, додаткові функції Finance) — `Docs/Як можна розширити цей проєкт надалі.txt`

## Документація

- `Docs/ERP_Development_Plan.md` — високорівневий план на 12 етапів (українською)
- `Docs/Stages/` — детальні чек-листи на етап (Етапи 1–31 реалізовано, Етапи 32–38 — міграція на мікросервіси; Етап 23 — це транзакційний Outbox, тож Етап 22 не обіцяє гарантованої доставки)
- `Docs/Architecture/Context-Map.md` — контекст-мапа: контексти, схеми, публіковані/споживані події, статуси контрактів, закриття боргів зв'язності (Stage 31)
- `Docs/Architecture/Api-Route-Ownership.md` — карта «маршрут → майбутній сервіс», правила версіонування API і зафіксований error-контракт (Stage 31, Крок 6)
- `Docs/ADR/` — записи архітектурних рішень: 0001 RabbitMQ + MassTransit, 0002 база даних на сервіс, 0003 eventual consistency статусу оплати замовлення, 0004 версіонування контрактів
- `Docs/Stages/Microservices-Migration-Roadmap.md` — індекс і стратегія міграції Етапів 30–38
- `Docs/Як можна розширити цей проєкт надалі.txt` — ідеї майбутніх розширень
