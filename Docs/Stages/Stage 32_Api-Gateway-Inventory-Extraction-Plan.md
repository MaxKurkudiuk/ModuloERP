# 📋 План: API Gateway та виокремлення Inventory-сервісу (Stage 32)

Перший реальний крок strangler-міграції: з'являється **`ERP.Gateway`** (YARP), який стає єдиною точкою входу для Angular, і **`ERP.Services.Inventory`** — самостійний процес із власною базою `erp_inventory`. Решта моноліту продовжує працювати за gateway. Маршрути `/api/warehouses/*` і `/api/stocks/*` перемикаються на новий сервіс; за потреби — миттєвий відкат одним прапорцем конфігурації.

> **Стан на старт (після Stage 31):** модулі розв'язані, міжконтекстні події йдуть через RabbitMQ, Finance/Analytics не мають прямих залежностей. `ERP.API` досі хостить усі контролери; `InventoryDbContext` працює зі схемою `inventory` у спільній БД `modulo_erp_db`; `InventoryService` читає каталог через `ICatalogReader`; обробники `OrderCreatedEventHandler`/`OrderCancelledEventHandler` — MediatR/MassTransit-consumers у моноліті.

---

## 🧭 Ключові рішення етапу

* **Gateway без бізнес-логіки.** `ERP.Gateway` лише маршрутизує, перевіряє JWT, додає `X-Correlation-Id`, обмежує частоту запитів і прокидає CORS. Жодних DbContext-ів.
* **Frontend не змінюється.** `ApiService` і надалі звертається до `https://localhost:7001/api`; gateway слухає ті самі порти, що раніше `ERP.API`, і маршрутизує за префіксом.
* **Inventory — перший сервіс.** Найнижча зв'язність, чіткі дані (склади/залишки/рухи), зрозумілі події. Він стає шаблоном для Sales/Finance.
* **Окрема БД, та сама схема.** Нова база `erp_inventory`, схема `inventory` зберігається — міграції та SQL майже не змінюються, знижується ризик.
* **Події замість MediatR-хендлерів.** `OrderSubmittedIntegrationEvent` → резерв (Stage 33), `OrderCommittedIntegrationEvent` → списання, `OrderCancelledIntegrationEvent` → повернення. Усі — з Inbox і бізнес-дедуплікацією.
* **Перемикання маршруту, а не видалення коду.** Контролери Inventory у монолозі спочатку лишаються «мертвим» кодом за gateway; видаляються після стабілізації (Stage 38).
* **Українські тексти, доступи, світла тема.** Формати помилок і RBAC (`Admin`/`Manager`/`WarehouseWorker`) зберігаються; UI не змінюється.

---

## 🌐 Крок 1. `ERP.Gateway` (YARP)

* [ ] Створити web-проєкт `ERP.Gateway` (net10.0) у `ModuloERP.slnx`; пакети `Yarp.ReverseProxy`, `Microsoft.AspNetCore.Authentication.JwtBearer`, `Microsoft.AspNetCore.RateLimiting`.
* [ ] `Program.cs`:
  ```csharp
  builder.Services.AddReverseProxy().LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"));
  builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(...);
  builder.Services.AddAuthorization();
  builder.Services.AddRateLimiter(o => o.AddFixedWindowLimiter("api", l => { l.Window = TimeSpan.FromSeconds(1); l.PermitLimit = 50; }));
  ```
* [ ] `appsettings.json` → `ReverseProxy` з маршрутами (специфічні — перед catch-all):
  ```json
  {
    "ReverseProxy": {
      "Routes": {
        "inventory-warehouses": {
          "ClusterId": "inventory",
          "Match": { "Path": "/api/v1/warehouses/{**catch-all}" },
          "Transforms": [{ "PathPattern": "/api/warehouses/{**catch-all}" }]
        },
        "inventory-stocks": {
          "ClusterId": "inventory",
          "Match": { "Path": "/api/v1/stocks/{**catch-all}" },
          "Transforms": [{ "PathPattern": "/api/stocks/{**catch-all}" }]
        },
        "monolith": { "ClusterId": "monolith", "Match": { "Path": "/api/{**catch-all}" } }
      },
      "Clusters": {
        "inventory": { "Destinations": { "d1": { "Address": "http://localhost:5101/" } } },
        "monolith": { "Destinations": { "d1": { "Address": "http://localhost:5001/" } } }
      }
    }
  }
  ```
  > YARP обробляє маршрути за `Order` (менше значення — вищий пріоритет); специфічні маршрути мають стояти раніше за catch-all, інакше `/api/{**catch-all}` перехопить усе.
* [ ] Додати middleware `CorrelationIdMiddleware`: читає `X-Correlation-Id` або генерує `Guid`, кладе в `HttpContext.Items`, `Activity.Current`, заголовок відповіді та `ILogger` scope.
* [ ] JWT: та сама схема/ключ, що й у моноліті (`JwtSettings`), плюс `MapInboundClaims=false`; gateway лише валідовує токен, сервіси — теж (defense in depth).
* [ ] CORS для `http://localhost:4200`; rate limiting на `/api/*` (окремий ліміт на `POST /api/orders`).
* [ ] Health: `/health/live` (процес), `/health/ready` (усі cluster-и доступні); метрики YARP через OpenTelemetry.
* [ ] Swagger aggregation не робимо: кожен сервіс має власний Swagger; gateway лише проксіює.

---

## 🏗 Крок 2. `ERP.Services.Inventory`

* [ ] Створити `ERP.Services.Inventory` (web-проєкт), який посилається на `ERP.Modules.Inventory` (клас-бібліотека на перехідний період), `ERP.Contracts`, `ERP.Messaging`; **не** посилається на `ERP.Core.Data`/інші модулі.
* [ ] Власний `Program.cs`: `ConfigureInventory()`, `ConfigureDbContext<InventoryDbContext>` з `ConnectionStrings:Inventory`, `AddErpMessaging()`, `AddHealthChecks()`, `AddValidatorsFromAssemblyContaining`.
* [ ] `InventoryDbContext` → connection `Host=...;Database=erp_inventory;...`; `HasDefaultSchema("inventory")` лишається.
* [ ] Перенести `WarehousesController` і `StocksController` у сервіс (фізично перемістити файли або створити тонкі контролери, що викликають ті самі сервіси).
* [ ] `ICatalogReader`: на час перехідного періоду — HTTP-реалізація до моноліту (`/api/items`), з таймаутом 2 с і retry; після Stage 34 — до Core-сервісу.
* [ ] Swagger, `/health/live|ready`, `/metrics`, `X-Service-Version`; українські помилки.
* [ ] Додати `Dockerfile` (повний — Stage 35, але мінімальний робочий образ бажано вже тут).

---

## 🗄 Крок 3. Окрема база `erp_inventory` і перенесення даних

* [ ] Додати в `docker-compose.yml` init-скрипт `docker/postgres/init/01-databases.sql`, який створює `erp_inventory` (а пізніше й інші БД).
* [ ] Згенерувати/застосувати міграції `InventoryDbContext` до нової БД:
  ```bash
  dotnet ef database update --context InventoryDbContext \
    --project ERP.Modules.Inventory --startup-project ERP.Services.Inventory
  ```
* [ ] Перенести дані (коротке вікно заморозки записів):
  * варіант A (рекомендовано): `pg_dump --schema=inventory modulo_erp_db | psql erp_inventory`;
  * варіант B: логічна копія `INSERT ... SELECT` через `dblink`/`postgres_fdw` для нульового простою.
* [ ] Після копіювання: перевірити кількості (`Warehouses`, `Stocks`, `StockMovements`), `max(Id)`, контрольні суми `sum(Quantity)` по `(WarehouseId, ItemId)`.
* [ ] Зафіксувати `__EFMigrationsHistory` нової БД; переконатися, що міграції не намагаються створити існуючі таблиці.
* [ ] Додати скрипт `scripts/verify-inventory-migration.sql` для повторної перевірки.

---

## 🔁 Крок 4. Події замість MediatR-хендлерів

* [ ] Замінити `OrderCreatedEventHandler`/`OrderCancelledEventHandler` (MediatR) на MassTransit consumers у `Inventory`:
  * `OrderSubmittedIntegrationEvent` → `ReserveStockCommand` (Stage 33; поки — перевірка доступності);
  * `OrderCommittedIntegrationEvent` → списання залишків + `StockMovement` (`Outbound`/`Inbound` за поточними правилами);
  * `OrderCancelledIntegrationEvent` → повернення залишків + компенсаційний рух.
* [ ] Публікувати `StockLevelChangedIntegrationEvent` після кожного `adjust`/`transfer`/`commit`/`cancel` та `StockMovementRecordedIntegrationEvent` для журналу.
* [ ] Забезпечити ідемпотентність: `StockMovements` отримує `Reference` (`ORDER-{id}`, `PO-{id}`) + унікальний індекс `(Reference, ItemId, Type)`; повторна подія не створює другий рух.
* [ ] Перенести логіку `InsufficientStockException` у контрактний код відповіді (`409` + `problemCode`), щоб Sales міг показати українське повідомлення.

---

## 🔀 Крок 5. Перемикання трафіку (cutover)

* [ ] Запустити моноліт (`ERP.API`, порт 5001), Inventory-сервіс (5101) і gateway (7001/5001).
* [ ] Перевірити паритет: однакові відповіді `GET /api/stocks/{warehouseId}`, `GET /api/stocks/movements`, `GET /api/warehouses` через старий і новий шлях (diff-скрипт).
* [ ] Увімкнути маршрути Inventory у gateway; перевірити UI «Склад» і «Історія операцій».
* [ ] Прапорець відкату: `Gateway:Routes:inventory:Enabled=false` → маршрут повертається на моноліт (destination `monolith`), без перезбірки.
* [ ] Після стабілізації (узгоджений період) вимкнути Inventory-контролери в моноліті (`Modules:Inventory:Enabled=false` або видалення реєстрації) — код лишається до Stage 38.
* [ ] Моніторинг: 5xx, latency, кількість повідомлень, довжина черг; алерт на розбіжність залишків між БД (тимчасовий reconciliation-job).

---

## 🧪 План тестів

* [ ] `GatewayRoutingTests`: `/api/v1/warehouses` → Inventory; `/api/orders` → моноліт; невідомий шлях → 404; некоректний cluster → 502 з українським текстом.
* [ ] `GatewayAuthTests`: без токена → 401; `WarehouseWorker` → доступні складські ендпоінти; `Admin` → усі; CORS preflight.
* [ ] `InventoryServiceTests` (перенесені + нові): CRUD складів, adjust/transfer, журнал рухів, фільтри, пагінація — ідентичні старій поведінці.
* [ ] `InventoryConsumerTests`:
  * `OrderCommittedIntegrationEvent` списує залишок рівно один раз;
  * повторна доставка не створює дубль `StockMovement`;
  * `OrderCancelledIntegrationEvent` повертає залишок; скасування без коміту — не повертає.
* [ ] `InventoryMigrationParityTests`: кількості/суми до і після копіювання збігаються (скрипт у CI на фікстурі).
* [ ] Регресія через gateway: наявні інтеграційні тести моноліту проходять із базовим URL gateway.

---

## 📚 Документація та фінальна верифікація

* [ ] Оновити `README.md`: архітектурна схема з gateway + Inventory, порти сервісів, команда запуску трьох процесів, прапорці cutover/rollback.
* [ ] Оновити `ERP.API.http`: базовий URL gateway, приклади Inventory-ендпоінтів через `/api/v1`.
* [ ] ADR `Docs/ADR/0005-yarp-gateway.md` і `0006-inventory-extraction.md` (чому Inventory перший, як копіювались дані, критерії відкату).
* [ ] Оновити `ARCHITECTURE.md`: `ERP.Gateway` (YARP) як точка входу, перший винесений сервіс `ERP.Services.Inventory` з власною БД `erp_inventory`, маршрутизація `/api/v1/*`, прапорці cutover/rollback.
* [ ] Ручний E2E:
  1. логін через gateway → токен;
  2. створити склад і скоригувати залишок → дані в `erp_inventory`;
  3. створити замовлення (моноліт) → Inventory-сервіс списав залишок; перевірити журнал рухів;
  4. вимкнути Inventory-маршрут gateway → запит іде в моноліт (rollback працює).
* [ ] `dotnet test`, `ng test`, `ng build` — зелені.

---

## 🚫 Поза межами Stage 32

* Резервування залишків і saga — Stage 33.
* Виокремлення Sales/Finance/Analytics — Stage 33–34.
* Kubernetes — Stage 36.
* Видалення Inventory-коду з моноліту — Stage 38.
* Міграція історичних даних понад поточний обсяг (архіви/партиції).

---

## ✅ Критерії готовності

* [ ] `ERP.Gateway` маршрутизує `/api/v1/*` між монолітом і Inventory-сервісом; JWT, CORS, rate limit, correlation-id працюють.
* [ ] `ERP.Services.Inventory` працює з власною БД `erp_inventory`; міграції застосовані; дані перенесені й перевірені.
* [ ] Inventory споживає події замовлень і публікує зміни залишків; повторна доставка ідемпотентна.
* [ ] UI «Склад», «Історія операцій» і створення замовлення працюють через gateway без змін у фронтенді.
* [ ] Є прапорець миттєвого відкату маршруту на моноліт.
* [ ] Health/metrics/Swagger кожного процесу доступні; алерти на помилки маршрутизації налаштовані.
* [ ] `dotnet test`, `ng test`, `ng build` — зелені; README/ADR оновлені.
