# 📋 План: API Gateway та виокремлення Inventory-сервісу (Stage 32)

Перший реальний крок strangler-міграції: з'являється **`ERP.Gateway`** (YARP), який стає єдиною точкою входу для Angular, і **`ERP.Services.Inventory`** — самостійний процес із власною базою `erp_inventory`. Решта моноліту продовжує працювати за gateway. Маршрути `/api/warehouses/*`, `/api/stocks/*` (і їхні аліаси `/api/v1/*` зі Stage 31) перемикаються на новий сервіс; за потреби — миттєвий відкат одним прапорцем конфігурації.

> **Стан на старт (після Stage 31).** Модулі розв'язані: немає `ProjectReference` між модулями, Finance ←/→ Sales, Analytics ← Core/Inventory/Sales, CRM/Delivery/Purchasing — через контракти/проєкції; каталог читається через `ICatalogReader`; Analytics працює лише з власним `AnalyticsDbContext`; architecture tests (`ERP.ArchitectureTests`) забороняють міжмодульні посилання; є `/api/v1/...` аліаси та `Docs/Architecture/Api-Route-Ownership.md`. `InventoryService` та `StockMovementExportService` більше не інжектять `CoreDbContext`.
>
> **Фактичний стан на 2026-12-22** (на гілці Stage 31 виконано лише Крок 1 — context map, ADR 0002–0004 і оновлений план; Кроки 2–6 ще не реалізовані; перевірено по коду):
> * **`ERP.Gateway` і `ERP.Services.Inventory` ще не існують**, YARP у solution не підключений. Увесь трафік обслуговує `ERP.API` (launch profile `https`: `https://localhost:7001;http://localhost:5001`). Angular dev `ApiService` бере базовий URL з `window.__ERP_API_URL__` (`erp-frontend/public/config.js`, дефолт `https://localhost:7001/api`), а контейнерний frontend (`erp-frontend/nginx.conf`) проксує `/api/` → `erp_api:8080` (host-порт `5010` у compose). `erp-frontend` викликає саме `warehouses`, `stocks/{id}`, `stocks/adjust`, `stocks/transfer`, `stocks/movements`, `stocks/movements/export` та `orders` (не `/api/v1`).
> * **Inventory у монолозі:** `ERP.Modules.Inventory` (схема `inventory` у спільній `modulo_erp_db`): `InventoryDbContext` (`Warehouses`, `Stocks`, `StockMovements` + MassTransit outbox/inbox-таблиці з міграції `20261221145138_AddMassTransitOutbox`), `InventoryService`, `StockMovementExportService`, `StockReturnService`, `StockReceiptService`, валідатори. Контролери — в `ERP.API/Controllers`: `WarehousesController` (`/api/warehouses`, CRUD; `Admin,Manager`) і `StocksController` (`/api/stocks`: `GET {warehouseId}`, `GET movements`, `GET movements/export`, `POST adjust`, `POST transfer`; `Admin,Manager,WarehouseWorker`). `InventoryService`/`StockMovementExportService` ще інжектять `CoreDbContext` (каталог) — Stage 31 Крок 4 має замінити це на `ICatalogReader`/проєкцію.
> * **Читання залишків/журналу зараз не в Inventory:** `GET /api/stocks/{warehouseId}` і `GET /api/stocks/movements` відповідають через MediatR-запити Analytics (`GetStockLevelsQuery`, `GetStockMovementsQuery` над `AnalyticsDbContext` — `StockLevelReadModels`/`StockMovementReadModels`); export читає журнал Inventory напряму через `IStockMovementExportService` (і `CoreDbContext` для назв товарів). Окремих Inventory-запитів читання у модулі немає.
> * **Шина/події:** `ERP.Messaging.AddErpMessaging` + `ERP.API/Extensions/MessagingExtension.cs` вмикають MassTransit/RabbitMQ лише коли `Messaging:Mode != InProcess` і `RabbitMq:Enabled`; дефолт `appsettings.json` — `InProcess`, `OutboxEnabled=false`; `docker-compose.yml` виставляє `erp_api` `Messaging__Mode: "Dual"`. У `ERP.Modules.Inventory` вже є `InventoryOrderCancelledConsumer` (`OrderCancelledIntegrationEvent` → `IStockReturnService`, `Reference="ORD-{orderId}"`, Idempotency key + legacy NULL-Reference guard) і `InventoryPurchaseOrderReceivedConsumer` (`PurchaseOrderReceivedIntegrationEvent` → `IStockReceiptService`, `Reference="PO-{id}"`), а також legacy MediatR-хендлери `OrderCreatedEventHandler` (in-tx списання залишку, `InsufficientStockException` → rollback замовлення), `OrderCancelledEventHandler`, `PurchaseOrderReceivedEventHandler`. `InventoryService` публікує `WarehouseChangedIntegrationEvent` (Create/Update/Delete) і `StockLevelChangedIntegrationEvent` (adjust/transfer) через `IEventPublisher`; `StockReturnService`, `StockReceiptService`, `OrderCreatedEventHandler` подій про зміну залишку не публікують.
> * **Outbox:** `IEventPublisher` → `IOutbox` → `CoreDbContext` (`core."OutboxMessages"`), а `OutboxProcessor` + `IOutboxContractDispatcher` живуть у `ERP.API`/`ERP.Core`. Окремий сервіс із власною БД не може користуватися цим core-журналом без доступу до `core`-БД.
> * **Контракти:** `OrderSubmittedIntegrationEvent` (публікується Sales post-commit, споживачів немає), `OrderCommittedIntegrationEvent` (споживають Finance/CRM/Analytics, не Inventory), `OrderCancelledIntegrationEvent` (Inventory/Finance/Analytics/CRM), `PurchaseOrderReceivedIntegrationEvent` (Inventory/Finance/Analytics), key-only `StockLevelChangedIntegrationEvent` (`(WarehouseId, ItemId)`), `WarehouseChangedIntegrationEvent`; `StockMovementRecordedIntegrationEvent`, `StockReservedIntegrationEvent`, `StockReservationFailedIntegrationEvent` — dormant (резерв/сага — Stage 33). `OrderCreatedEvent`/`OrderCancelledEvent`/`PurchaseOrderReceivedEvent` — legacy in-process події `ERP.Core/Events`.

---

## 🧭 Ключові рішення етапу

* **Gateway без бізнес-логіки.** `ERP.Gateway` лише маршрутизує (`/api/*` і `/api/v1/*`), валідовує JWT, додає/проброшує `X-Correlation-Id`, обмежує частоту запитів, віддає CORS, health і metrics. Жодних DbContext-ів, Swagger-агрегації чи бізнес-правил.
* **Frontend не змінюється.** `ApiService` і далі звертається до `https://localhost:7001/api` (host dev) або `ERP_API_URL=/api` (контейнер); gateway слухає ті самі порти `7001/5001`, що раніше `ERP.API`. Моноліт переїжджає за gateway на внутрішній порт (`5100` у host dev; `erp_api:8080` у compose), Inventory-сервіс — на `5101` (host dev) / `erp_inventory:8080` (compose). Контейнерний nginx проксує `/api/` на gateway; `config.js` не змінюється.
* **Inventory — перший сервіс.** Найнижча зв'язність, чіткі дані (склади/залишки/рухи), зрозумілі події. Він стає шаблоном для Sales/Finance.
* **Inventory володіє і записом, і читанням своїх ендпоінтів.** `/api/warehouses/*`, `/api/stocks/*` (включно з `GET {warehouseId}`, `movements`, `movements/export`) після cutover обслуговуються `ERP.Services.Inventory` з власного `InventoryDbContext`/запитів, без викликів `GetStockLevelsQuery`/`GetStockMovementsQuery` з `ERP.Modules.Analytics`. DTO/фільтри/пагінація/404-семантика зберігаються.
* **Окрема БД, та сама схема.** Нова база `erp_inventory`, схема `inventory` зберігається — міграції майже не змінюються. **Перехідний період:** моноліт ще виконує legacy in-tx хендлери (`OrderCreatedEventHandler` тощо) до Stage 33, тому його `InventoryDbContext` теж тимчасово дивиться в `erp_inventory` (одна БД, одна схема, без dual-write у дві бази); після Stage 33/38 реєстрацію Inventory у монолозі прибирають.
* **Події Inventory — через власний outbox сервісу.** Inventory-сервіс споживає вже наявні контракти (`OrderCancelledIntegrationEvent`, `PurchaseOrderReceivedIntegrationEvent`) і публікує власні факти (`WarehouseChangedIntegrationEvent`, `StockLevelChangedIntegrationEvent`, за потреби `StockMovementRecordedIntegrationEvent`) через MassTransit EF outbox над `InventoryDbContext` (`AddEntityFrameworkOutbox<InventoryDbContext>` + `UseBusOutbox` — у сервісі один DbContext/один bus, обмеження Stage 30 знято) або локальний адаптер `IEventPublisher` → `IPublishEndpoint`; core `IOutbox`/`OutboxProcessor` не використовуються.
* **Legacy-хендлери замовлень не видаляються в Stage 32.** `OrderCreatedEventHandler` (in-tx списання + rollback за `InsufficientStockException`), `OrderCancelledEventHandler`, `PurchaseOrderReceivedEventHandler` лишаються в монолозі до Stage 33 (D5 Phase 2). `OrderCommittedIntegrationEvent` Inventory не споживає (він не змінює залишків — списання відбувається при створенні замовлення); `OrderSubmittedIntegrationEvent`, `StockReserved`/`StockReservationFailed`, `ReserveStockCommand`/`ReleaseStockCommand` — Stage 33, не Stage 32.
* **Перемикання маршруту, а не видалення коду.** Контролери Inventory у монолозі спочатку лишаються «мертвим» кодом за gateway; видаляються після стабілізації (Stage 38). Rollback-прапорець `Gateway:Routes:inventory:Enabled=false` повертає Inventory-маршрути на кластер моноліту без перезбірки; дані в `erp_inventory` ті самі, тож відкат коректний.
* **Каталог — через `ICatalogReader`.** Inventory-сервіс реєструє `HttpCatalogReader` (Polly: timeout 2 с, retry 2, circuit breaker) до моноліту/Core (`/api/items` або `/api/v1/items`), повертає `CatalogItemSnapshot` для `ItemName`/`ItemCode`; після Stage 34 — до Core-сервісу. Жодного `CoreDbContext` у сервісі.
* **Українські тексти, доступи, світла тема.** Формати помилок (`ProblemDetails`) і RBAC (`Admin`/`Manager`/`WarehouseWorker`) зберігаються; `ExceptionHandlingMiddleware`-мапінг сервісу: `KeyNotFoundException` → 404, `InvalidOperationException` → 400, `InsufficientStockException` → 409; валідація → `ValidationProblem`. UI не змінюється.

---

## 🌐 Крок 1. `ERP.Gateway` (YARP)

* [x] Створити web-проєкт `ERP.Gateway` (`net10.0`) у `ModuloERP.slnx`; пакети `Yarp.ReverseProxy`, `Microsoft.AspNetCore.Authentication.JwtBearer`, `Microsoft.AspNetCore.RateLimiting` (і `prometheus-net.AspNetCore` для `/metrics`). Додати csproj `ERP.Gateway` до restore-cache `COPY`-списку кореневого `Dockerfile` (за правилом `AGENTS.md`; `ERP.Services.Inventory` буде додано у Кроці 2 — проєкції ще немає) і оновити `docker-compose.yml`/локальні launch-профілі.
* [x] `Program.cs`:
  ```csharp
  builder.Services.AddReverseProxy()
      .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"));
  builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
      .AddJwtBearer(options =>
      {
          options.MapInboundClaims = false;
          options.TokenValidationParameters = new TokenValidationParameters
          {
              ValidateIssuer = true,
              ValidateAudience = true,
              ValidateIssuerSigningKey = true,
              ValidIssuer = builder.Configuration["JwtSettings:Issuer"],
              ValidAudience = builder.Configuration["JwtSettings:Audience"],
              IssuerSigningKey = new SymmetricSecurityKey(
                  Encoding.UTF8.GetBytes(builder.Configuration["JwtSettings:Secret"]!)),
          };
      });
  builder.Services.AddAuthorization();
  builder.Services.AddRateLimiter(o => o.AddFixedWindowLimiter("api",
      l => { l.Window = TimeSpan.FromSeconds(1); l.PermitLimit = 50; }));
  ```
  JWT-секрет у `appsettings.json` порожній (як в `ERP.API`), задається user-secret `JwtSettings:Secret`; gateway лише валідовує токен, downstream-сервіси валідують його повторно (defense in depth).
* [x] `appsettings.json` → `ReverseProxy` з явним `Order` (специфічні маршрути — перед catch-all) і обома наборами шляхів:
  ```json
  {
    "ReverseProxy": {
      "Routes": {
        "inventory-warehouses-v1": {
          "ClusterId": "inventory", "Order": 0,
          "Match": { "Path": "/api/v1/warehouses/{**catch-all}" },
          "Transforms": [{ "PathPattern": "/api/warehouses/{**catch-all}" }]
        },
        "inventory-stocks-v1": {
          "ClusterId": "inventory", "Order": 0,
          "Match": { "Path": "/api/v1/stocks/{**catch-all}" },
          "Transforms": [{ "PathPattern": "/api/stocks/{**catch-all}" }]
        },
        "inventory-warehouses": {
          "ClusterId": "inventory", "Order": 1,
          "Match": { "Path": "/api/warehouses/{**catch-all}" }
        },
        "inventory-stocks": {
          "ClusterId": "inventory", "Order": 1,
          "Match": { "Path": "/api/stocks/{**catch-all}" }
        },
        "monolith-v1": {
          "ClusterId": "monolith", "Order": 2,
          "Match": { "Path": "/api/v1/{**catch-all}" }
        },
        "monolith": {
          "ClusterId": "monolith", "Order": 3,
          "Match": { "Path": "/api/{**catch-all}" }
        }
      },
      "Clusters": {
        "inventory": { "Destinations": { "d1": { "Address": "http://localhost:5101/" } } },
        "monolith": { "Destinations": { "d1": { "Address": "http://localhost:5100/" } } }
      }
    }
  }
  ```
  YARP обробляє маршрути за `Order` (менше значення — вищий пріоритет), тому Inventory-маршрути мають стояти раніше за catch-all інакше `/api/{**catch-all}` перехопить усе. У compose адреси кластерів перевизначаються env (`ReverseProxy__Clusters__inventory__Destinations__d1__Address=http://erp_inventory:8080/`, `...monolith...=http://erp_api:8080/`).
* [x] Rollback-прапорець `Gateway:Routes:inventory:Enabled` (default `true`): `IProxyConfigFilter` (`InventoryRouteRollbackFilter`) перечитує конфіг при кожному reload YARP; при `false` обидва Inventory-маршрути переадресовуються на `monolith`, із warning-логом. У host dev reloadable `appsettings.json` перемикає маршрути на льоту без рестарту; env-перевизначення в compose не reloadable і застосовується після перестворення контейнера. Прапорець не зачіпає JWT/CORS/rate-limit.
* [x] Додати middleware `CorrelationIdMiddleware`: читає `X-Correlation-Id` із запиту або генерує `Guid`, кладе в `HttpContext.Items`, `Activity.Current`, response-заголовок і `ILogger` scope; YARP-transform додає заголовок у downstream-запит. `IntegrationEvent.CorrelationId` у контрактах — окреме поле конверта (Stage 30), не плутати з HTTP-заголовком.
* [x] CORS для `http://localhost:4200` (`AllowAnyHeader/AllowAnyMethod`, як у `ERP.API`); rate limiting `api` на `/api/*` (окремий ліміт на `POST /api/orders`); обробка недоступного downstream → `502` з українським `ProblemDetails` (`title`/`detail`), а не сирий стек.
* [x] Health: `/health/live` (процес), `/health/ready` (доступність обох cluster-ів; перевірка через внутрішній liveness/TCP, не через role-gated `/health/*` API); `/metrics` (Prometheus) і scraping gateway у `prometheus/prometheus.yml`. Існуючі `/health*` у `ERP.API` лишаються `Admin/Manager`-захищеними (Stage 29), формат відповіді не змінюється.
* [x] Swagger aggregation не робимо: кожен сервіс має власний Swagger; gateway лише проксіює `/api/*`. Публічні порти: host dev gateway `https://localhost:7001` + `http://localhost:5001`, моноліт — `http://localhost:5100`, Inventory — `http://localhost:5101` (Крок 2; у Кроці 1 це лише адреса кластера в `appsettings.json` шлюзу).

---

## 🏗 Крок 2. `ERP.Services.Inventory`

* [x] Створити `ERP.Services.Inventory` (web-проєкт) у `ModuloERP.slnx`; посилання: `ERP.Modules.Inventory` (клас-бібліотека на перехідний період), `ERP.Contracts`, `ERP.Messaging`; **не** посилається на `ERP.Core.Data`/інші модулі. Транзитивний `ERP.Core` з `ERP.Modules.Inventory` допустимий лише як shared kernel (інтерфейси/винятки/legacy-типи подій); `CoreDbContext` у сервісі не реєструється. *(Виконано: проєкт у `slnx` і в restore-COPY кореневого `Dockerfile`; межу закріплено `ERP.ArchitectureTests/InventoryServiceBoundaryTests`.)*
* [x] Власний `Program.cs`: перенести/використати реєстрацію `ConfigureInventory()` (`IInventoryService` → `InventoryService`, `IStockMovementExportService` → `StockMovementExportService`, `IStockReceiptService` → `StockReceiptService`, `IStockReturnService` → `StockReturnService`, `AddValidatorsFromAssemblyContaining<CreateWarehouseValidator>()`) — реєстрацію винести з `ERP.API/Extensions/InventoryExtension.cs` у спільний extension, щоб моноліт і сервіс не дублювали; `ConfigureInventoryDbContext` з `ConnectionStrings:Inventory` (template + `DatabaseSettings:Password` user-secret, як у `ERP.API`), без реєстрації інших контекстів. *(Виконано: реєстрацію винесено в `ERP.Modules.Inventory/InventoryServiceCollectionExtensions.AddInventoryModule()`; `ERP.API/Extensions/InventoryExtension` делегує; fail-fast на JWT-секрет <32 байт і пароль БД.)*
* [x] `appsettings.json` сервісу: `ConnectionStrings:Inventory` → `Host=...;Database=erp_inventory;...` (пароль порожній), `JwtSettings` (Issuer/Audience як у `ERP.API`, Secret порожній), `RabbitMq`/`Messaging`, `Catalog:BaseUrl`; Swagger (`ERP.Services.Inventory.xml`), `/health/live|ready` (перевірка `InventoryDbContext` + RabbitMQ readiness), `/metrics`, заголовок `X-Service-Version`. Окремий `ExceptionHandlingMiddleware` (або винесений спільний) з тими самими мапінгами 404/400/409 і `application/problem+json`; валідатори віддають `ValidationProblem` з українськими повідомленнями. *(Виконано; у host dev `appsettings.Development.json` перевизначає БД на `modulo_erp_db` до Кроку 3; мапінг доповнено 503 для `MessagingUnavailableException`, генеричний 500 detail.)*
* [x] **Публікація подій без core-журналу:** зареєструвати власний outbox сервісу — `AddEntityFrameworkOutbox<InventoryDbContext>` + `UseBusOutbox` (таблиці `inventory."OutboxMessage"`, `inventory."OutboxState"`, `inventory."InboxState"` уже створені міграцією `AddMassTransitOutbox`) або тонкий адаптер `IEventPublisher` → `IPublishEndpoint.Publish`. Прибрати залежність від `CoreDbContext`/`OutboxProcessor`/`CoreExtension`; `ERP.Modules.Inventory` продовжує викликати `IEventPublisher`, але в сервісі реєструється локальна реалізація. Перевірити, що `WarehouseChangedIntegrationEvent` (Create/Update/Delete) і `StockLevelChangedIntegrationEvent` (adjust/transfer) публікуються після commit, як зараз; публікацію для return/receipt/order-created decrement додати (див. Крок 4). *(Виконано: обидва варіанти — outbox + `BusEventPublisher`, який після publish робить flush `InventoryDbContext.SaveChangesAsync` (інакше посткомітний факт губиться при dispose скоупу — фікс рев'ю C1). Розширення публікацій на return/receipt/order-created decrement — Крок 4.)*
* [x] Зареєструвати MassTransit-consumers `InventoryOrderCancelledConsumer`, `InventoryPurchaseOrderReceivedConsumer` (`AddConsumers(typeof(ERP.Modules.Inventory.AssemblyMarker).Assembly)`), увімкнути `Messaging:Mode=Broker/Dual` для сервісу (сервіс не має MediatR-фолбеку для чужих подій, тому шина обов'язкова); налаштувати `RabbitMq:ServiceName` (наприклад `erp-inventory`), щоб імена черг не збігалися з монолітом. *(Виконано: реєструються всі консьюмери збірки модуля; без шини (`InProcess`/`RabbitMq:Enabled=false`) сервіс кидає на старті.)*
* [x] Перенести `WarehousesController` і `StocksController` у сервіс (фізично перемістити файли або створити тонкі копії з тими самими сигнатурами/атрибутами/маршрутами): `[Route("api/[controller]")]`, ролі `Admin,Manager` для складів і `Admin,Manager,WarehouseWorker` для залишків; зберегти `ValidationProblem`/`ModelState`-поведінку валідаторів. Сервіс виставляє саме не-v1 маршрути `/api/...`: gateway переписує `/api/v1/...` → `/api/...` для Inventory (а моноліт під час rollback приймає їх через власний `ApiVersioningMiddleware`). *(Виконано: тонкі копії в сервісі; контролери моноліту лишаються зареєстрованими до cutover — видалення після стабілізації, Крок 5/Stage 38.)*
* [x] При створенні сервісу переключити адресу кластера `inventory` в `ERP.Gateway/appsettings.Development.json` з `http://localhost:5100/` (тимчасове значення Кроку 1 для host dev — поки сервісу немає, gateway-маршрути Inventory обслуговує моноліт) на `http://localhost:5101/`; базові `appsettings.json` gateway та compose-енв зберігають заплановані адреси (`5101` / `erp_inventory:8080`). *(Виконано: Development → `5101`, compose-енв → `erp_inventory:8080`.)*
* [x] **Власні запити читання залишків/журналу в Inventory (нове, закриває залежність від Analytics):**
  * [x] `GET /api/stocks/{warehouseId}` — реалізувати запит над `InventoryDbContext` (`Stocks` + `Warehouses`; 404 для невідомого складу, як `GetStockLevelsQueryHandler`), `ItemName`/`ItemCode` — через `ICatalogReader.GetItemsAsync` (або локальну `ItemSnapshot`-проєкцію);
  * [x] `GET /api/stocks/movements` — `PagedResult<StockMovementDto>` з тими самими фільтрами/пагінацією (`StockMovementQuery`: `Page` clamp ≥1, `PageSize` clamp 1..100, `WarehouseId` по обох боках трансферу, `Type`, `FromDate`/`ToDate` з `EnsureUtc`, сортування `CreatedAt DESC, Id DESC`), назви складів з власної таблиці, назви/коди товарів через `ICatalogReader`; `Type` залишається enum-числом (глобального `JsonStringEnumConverter` немає);
  * [x] `GET /api/stocks/movements/export` — `IStockMovementExportService` без змін у форматі `.xlsx`/`.csv`; замінити `_coreDb.Items` на `ICatalogReader`, зберегти `StockMovementExportFormats.TryParse` → 400 з українським текстом; *(заміна на `ICatalogReader` виконана ще у Stage 31 Крок 4 — модуль уже не інжектить `CoreDbContext`;)*
  * [x] `POST /api/stocks/adjust`, `POST /api/stocks/transfer` — наявний `InventoryService`; `ItemName`/`ItemCode` у відповіді брати через `ICatalogReader` замість `CoreDbContext`;
  * [x] `Id` у `StockDto`/`StockMovementDto` — непрозорий ключ; семантика полів/порядку/404 має збігатися з колишніми Analytics-відповідями (паритетний тест). *(Семантика реалізована в `StockReadService`; сам паритетний тест ще не написаний — див. «План тестів».)*
* [x] `ICatalogReader`: використати контракт із Stage 31; у `ERP.Services.Inventory` зареєструвати `HttpCatalogReader` (Polly timeout 2 с, retry 2, circuit breaker) до `Catalog:BaseUrl` (`/api/items` або `/api/v1/items` моноліту/Core); кешувати назви/коди за потреби, щоб читання залишків/журналу не деградувало; коректно поводитися з таймаутом/невідомим item (`"-"` як зараз). *(Виконано: `HttpCatalogReader` читає `api/v1/items`, проброшує bearer-токен викликача, деградує в empty при збої. Кешування не реалізовано — опція «за потреби». Фолбек — «—» (em dash), як у вилучених Analytics-запитах; «-» у тексті цього пункти неточний.)*
* [x] CORS у сервісі не потрібен (трафік лише через gateway/внутрішня мережа), але JWT-auth валідація реєструється з тим самим `JwtSettings` (defense in depth); логування кореляційного id із заголовка gateway. *(Виконано: CORS не реєструється; JWT re-validation; `CorrelationIdMiddleware` з echo/log scope/`CorrelationContext`.)*
* [x] Мінімальний робочий `Dockerfile`/compose-сервіс для Inventory (повний — Stage 35): образ слухає `8080`, публікується на `127.0.0.1:5101` (host) або внутрішній `erp_inventory:8080`; прибрати Inventory-контролери з реєстрації `ERP.API` після cutover (але лишити `InventoryDbContext` + legacy handlers до Stage 33, див. Крок 5). *(Виконано: `ERP.Services.Inventory/Dockerfile` + compose `erp_inventory` internal-only (без host-порту — host dev запускає сервіс напряму на `5101`); prometheus job `erp_inventory`; CI-шаг збірки образу. Контролери моноліту не знято — після cutover, згідно з планом.)*

> **Нотатка реалізації Кроку 2 (2026-12-30; uncommitted).** Крок 2 реалізовано; деталі, верифікація та фікси рев'ю — у `Docs/STATE.md` (Current work). Перехідно host dev (`appsettings.Development.json` сервісу) і compose-контейнер `erp_inventory` використовують схему `inventory` БД `modulo_erp_db` — окрема БД `erp_inventory` та переключення підключень (Development/compose) — Крок 3 (див. вище). У перехідний період моноліт і сервіс обидва споживають інтеграційні події Inventory з різних черг (`RabbitMq:ServiceName`: `erp-api` проти `erp-inventory`), ідемпотентність — natural keys `Reference`. Тести сервісу (`InventoryReadQueryTests`, outbox-flush harness) ще не написані — див. «План тестів».

---

## 🗄 Крок 3. Окрема база `erp_inventory` і перенесення даних

* [x] Додати в `docker-compose.yml` init-скрипт `docker/postgres/init/01-databases.sql`, який створює `erp_inventory` (idempotent; у `postgres:17` init-скрипти виконуються лише на порожньому `pgdata`, тому для існуючого dev-тому зафіксувати в README команду `docker exec ... psql -U erp_admin -d postgres -c "CREATE DATABASE erp_inventory;"` або `scripts/create-inventory-db.sql`). *(Виконано: скрипт створено, idempotent через `\gexec`, монтується read-only у `erp_db`; для існуючих томів команду ручного створення зафіксовано в README та хедері скрипта.)*
* [x] Згенерувати/застосувати міграції `InventoryDbContext` до нової БД (усі 4 міграції, включно з `20261221145138_AddMassTransitOutbox`):
  ```bash
  dotnet ef database update --context InventoryDbContext \
    --project ERP.Modules.Inventory --startup-project ERP.Services.Inventory
  ```
  `InventoryDbContext` → connection `Host=...;Database=erp_inventory;...`; `HasDefaultSchema("inventory")` лишається; підтвердити, що outbox/inbox-таблиці створені в `inventory`-схемі нової БД. *(Виконано: команда плану спрацювала як є (`--startup-project ERP.Services.Inventory`); застосовано всі 4 міграції; історія `__EFMigrationsHistory` нової БД = рівно 4 міграції Inventory.)*
* [x] Перенести дані (коротке вікно заморозки записів):
  * [x] варіант A (рекомендовано): `pg_dump --schema=inventory --no-owner --no-privileges modulo_erp_db | psql erp_inventory` (або `pg_dump --schema-only` + `INSERT ... COPY` для бізнес-таблиць); після перенесення очистити/не копіювати старі рядки MassTransit outbox/inbox (`inventory."OutboxMessage"`, `"OutboxState"`, `"InboxState"`), щоб не затягнути непотрібний стан; *(виконано: data-only pg_dump по таблицях у порядку FK; outbox/inbox-рядки не копіювались — були порожніми; 7 Warehouses / 11 Stocks / 46 StockMovements;)*
  * варіант B: логічна копія `INSERT ... SELECT` через `dblink`/`postgres_fdw` для нульового простою;
  * [x] зафіксувати послідовності: `setval(pg_get_serial_sequence('inventory."Warehouses"', 'Id'), max("Id"))` і аналогічно `Stocks`, `StockMovements` (або `GENERATED BY DEFAULT IDENTITY`/serial — перевірити фактичні типи), щоб нові записи не конфліктували з перенесеними Id. *(виконано: pg_dump `setval` підняв послідовності (наступне = max+1) — ручний `RESTART` не знадобився;)*
* [x] Після копіювання перевірити кількості (`Warehouses`, `Stocks`, `StockMovements`), `max(Id)`, контрольні суми `sum(Quantity)` по `(WarehouseId, ItemId)`, відсутність нових записів у старій `modulo_erp_db.inventory`; зафіксувати `__EFMigrationsHistory` нової БД (копіювання схеми має збігатися з історією міграцій; якщо ні — застосувати міграції). *(Виконано: `scripts/verify-inventory-migration.sql` проти обох БД — повний паритет; історія нової БД = 4 міграції Inventory.)*
* [x] Додати скрипт `scripts/verify-inventory-migration.sql` для повторної перевірки кількостей/сум/послідовностей і задокументувати команду в README. *(Виконано: скрипт додано; спосіб запуску проти обох БД — у хедері скрипта та README.)*
* [x] **Перехідне підключення моноліту:** `ERP.API` для свого `InventoryDbContext` (legacy in-tx хендлери `OrderCreatedEventHandler`/`OrderCancelledEventHandler`/`PurchaseOrderReceivedEventHandler` та сервіси, поки контролери ще зареєстровані) теж налаштовується на `erp_inventory` (`ConnectionStrings:Inventory`; `DbContextExtension` більше не створює `InventoryDbContext` на `modulo_erp_db`). Обидва процеси працюють з однією БД/схемою — жодних двох баз; прибрати цю реєстрацію після Stage 33/38. *(Виконано: `DbContextExtension` читає `ConnectionStrings:Inventory` (fail-fast без ключа); шаблон у `ERP.API/appsettings.json`; compose-енви `erp_api` і `erp_inventory` → `erp_inventory`; Development-override сервісу видалено. Стару схему `modulo_erp_db.inventory` лишено до Stage 33/38 (відкат) — вона має припинити отримувати записи.)*

---

## 🔁 Крок 4. Події та інтеграційні межі Inventory (без зміни бізнес-семантики)

* [ ] **Зберегти наявні шинні консьюмери:** `InventoryOrderCancelledConsumer` (`OrderCancelledIntegrationEvent` → `IStockReturnService`, `Reference="ORD-{orderId}"`, dedup + legacy NULL-Reference guard) і `InventoryPurchaseOrderReceivedConsumer` (`PurchaseOrderReceivedIntegrationEvent` → `IStockReceiptService`, `Reference="PO-{id}"`) переносяться в сервіс разом із `StockReturnService`/`StockReceiptService`; їхні записи йдуть у `erp_inventory`, ідемпотентність — наявні natural keys. Перевірити, що в монолозі ці ж consumers не дублюють обробку після cutover (у монолозі лишаються legacy MediatR-хендлери для in-tx шляху; увімкнення `Dual` не має давати подвійний рух — захист `Reference` зберігається).
* [ ] **Legacy in-tx хендлери замовлень не чіпати до Stage 33:** `OrderCreatedEventHandler` (списання при створенні замовлення, `InsufficientStockException` → 409/rollback), `OrderCancelledEventHandler` і `PurchaseOrderReceivedEventHandler` лишаються в монолозі й працюють із `erp_inventory` (Крок 3). Не додавати Inventory-consumer на `OrderCommittedIntegrationEvent` (це подвійне списання: поточна семантика — списання на створенні, а не на коміті/оплаті); не підключати `OrderSubmittedIntegrationEvent` до резервування і не публікувати `StockReserved`/`StockReservationFailed` у Stage 32 — це reservation saga Stage 33. `StockReservationFailedIntegrationEvent`/`StockReservedIntegrationEvent` лишаються dormant.
* [ ] **Публікація подій Inventory через сервісний outbox:** `WarehouseChangedIntegrationEvent` (Created/Updated/Deleted) і `StockLevelChangedIntegrationEvent` (key-only `(WarehouseId, ItemId)`) публікуються після commit через власний outbox/`IPublishEndpoint` (Крок 2), без `CoreDbContext`/`core."OutboxMessages"`. Додати відсутню публікацію `StockLevelChangedIntegrationEvent` (та, за рішенням Analytics, `StockMovementRecordedIntegrationEvent`) для `StockReturnService`, `StockReceiptService` і in-tx `OrderCreatedEventHandler`-списання — зараз InventoryService публікує лише adjust/transfer; якщо розширення змінює очікування тестів, оновити їх. Key-only payload залишається; якщо Analytics/Purchasing після Stage 31 не можуть діставати quantity без source-читання, розширити контракт backward-compatible полями за ADR 0004 (узгодити зі Stage 31 Крок 3/4).
* [ ] **Idempotency/Inbox:** увімкнути MassTransit inbox/outbox у сервісі; business-level natural-key ідемпотентність залишається основною (`Reference` для рухів, `Reference`+`ItemId` унікальний індекс, `PO-{id}`, `ORD-{id}`); повторна доставка `OrderCancelledIntegrationEvent`/`PurchaseOrderReceivedIntegrationEvent` — no-op. MessageId-рівневий inbox — за наявної інфраструктури Stage 30 (`UsePostgres(false)` не потрібен у сервісі з одним DbContext).
* [ ] **`InsufficientStockException`:** залишається in-process у монолозі (409 `ProblemDetails` через `ExceptionHandlingMiddleware`: `title: "Insufficient stock."`, український `detail`); контрактний `problemCode` не вводити у Stage 32 — для Stage 33 saga використає `StockReservationFailedIntegrationEvent.Reason`. Переконатися, що новий сервіс не ламає цей шлях під час cutover.
* [ ] **Оновити контрактний інвентар:** перевірити `Docs/Architecture/Context-Map.md` (Inventory service як publisher/consumer, `erp_inventory`, відсутність core-outbox у сервісі); за потреби оновити `Docs/Architecture/Api-Route-Ownership.md` (маршрути Inventory → `ERP.Services.Inventory`).

---

## 🔀 Крок 5. Перемикання трафіку (cutover)

* [ ] Запустити в host dev: моноліт `http://localhost:5100` (новий launch-профіль/`ASPNETCORE_URLS`, без конфлікту портів), Inventory `http://localhost:5101`, gateway `https://localhost:7001;http://localhost:5001`; у compose: `erp_inventory` (внутрішній `:8080`, host `127.0.0.1:5101`), gateway (`erp_gateway`, публічний `7001/5001` або `5010` замість `erp_api`), `erp_api` — internal `:8080`, `erp_frontend` nginx проксує `/api/` на gateway. Оновити `prometheus/prometheus.yml` (scrape gateway `/metrics`).
* [ ] Перед тим як ставити nginx перед gateway, налаштувати на gateway `UseForwardedHeaders` з явними `KnownProxies`/`KnownNetworks` (адреса nginx) і очищення/перезапис клієнтських forwarded-заголовків, щоб партиціювання анонімного rate-limit використовувало реальний IP клієнта, а не IP nginx; тут само термінуються TLS та живуть HTTPS redirect/HSTS (зараз їх немає — gateway слухає http+https без редіректу).
* [ ] Перевірити паритет до перемикання: однакові відповіді старого моноліту й нового Inventory-сервісу (напряму й через gateway) для `GET /api/warehouses`, `POST/PUT/DELETE /api/warehouses`, `GET /api/stocks/{warehouseId}`, `GET /api/stocks/movements`, `GET /api/stocks/movements/export` (xlsx/csv), `POST /api/stocks/adjust`, `POST /api/stocks/transfer`, помилок 400/404/409; окремо перевірити `ItemName/ItemCode` (HTTP catalog reader) і `Type` enum. Написати diff/parity-скрипт або тест.
* [ ] Увімкнути Inventory-маршрути в gateway для обох префіксів (`/api/warehouses/*`, `/api/stocks/*` і `/api/v1/...`); перевірити UI «Склад», «Історія операцій», завантаження `.xlsx`/`.csv`, створення замовлення (in-tx `OrderCreatedEventHandler` у монолозі списує залишок у `erp_inventory`), отримання PO (inbound через шинний consumer/legacy handler), скасування замовлення (повернення через `InventoryOrderCancelledConsumer`/legacy handler), повторну доставку подій.
* [ ] Прапорець відкату `Gateway:Routes:inventory:Enabled=false`: Inventory-маршрути йдуть на кластер `monolith` без перезбірки; перевірити, що UI працює, а дані ті самі (`erp_inventory`, оскільки моноліт дивиться туди ж). Після стабілізації (узгоджений період) прибрати реєстрацію/маршрутизацію Inventory-контролерів з `ERP.API` (сам код і legacy handlers лишаються до Stage 33/38).
* [ ] Моніторинг: 5xx/latency gateway, помилки маршрутизації до Inventory (502), довжина черг/DLQ RabbitMQ, outbox lag сервісу, тимчасовий reconciliation-job: порівнює залишки `erp_inventory` із Analytics `StockLevelReadModels` (допустиме відставання) та перевіряє, що в `modulo_erp_db.inventory` немає нових записів; алерти на розбіжність.

---

## 🧪 План тестів

* [x] `GatewayRoutingTests` (новий проєкт `ERP.Gateway.Tests`): `/api/warehouses`, `/api/stocks`, `/api/v1/warehouses`, `/api/v1/stocks` → Inventory; `/api/orders`, `/api/analytics`, `/api/auth` та невідомий `/api/...` → моноліт; невідомий поза `/api` шлях → 404; недоступний Inventory-cluster → 502 з українським `ProblemDetails`; `Gateway:Routes:inventory:Enabled=false` (статично і live reload) → Inventory-шляхи йдуть на моноліт; `X-Correlation-Id` генерується/проброшується/повертається; спуфінг `X-Forwarded-*` перезаписується.
* [x] `GatewayAuthTests` (разом із `GatewayHealthTests`/`GatewayConfigurationTests` в `ERP.Gateway.Tests`): без токена → 401 на gateway, downstream не викликається; `WarehouseWorker` → доступ до `/api/stocks/*`, 403 на `/api/warehouses/*`; `Admin`/`Manager` → усе; CORS preflight/actual з `http://localhost:4200` і негативний чужий Origin; невірний ключ/issuer/audience, `alg=none`, підмінений підпис, протермінований токен → 401 (downstream-валідація токена покрита наявними інтеграційними тестами як defense in depth); rate-limit понад ліміт → 429, окремі `api`/`orders-write`/`auth` ліміти з партиціюванням за користувачем/IP.
* [ ] `InventoryServiceTests` (перенесені/адаптовані наявні набори): `WarehouseCrudTests`, `StockMovementTests`, `StockTransferTests`, `StockMovementsExportTests`, `InsufficientStockTests`, `PurchaseReceiptTests`, `SuccessfulSaleTests`, `InventoryConsumerTests` — окремий fixture/collection із тестовою БД `erp_inventory` (або окрема схема/БД у тому ж Testcontainer) і без реєстрації чужих DbContext-ів. Перевірити ті самі статуси/українські тексти/DTO.
* [ ] `InventoryReadQueryTests`: `GET /api/stocks/{warehouseId}` (404, порожній склад, поля/назви через `ICatalogReader`), `GET /api/stocks/movements` (фільтри, трансфер з двох боків, `PageSize` clamp 1..100, UTC-межі, сортування `CreatedAt DESC, Id DESC`), export `.xlsx`/`.csv` з тим самим вмістом; HTTP-стаб `ICatalogReader` (таймаут/помилка → деградація назв, не 500).
* [ ] `InventoryConsumerTests` (наявні + нові): `OrderCancelledIntegrationEvent` повертає залишок рівно один раз (`ORD-{id}`, включно з legacy NULL-Reference guard); `PurchaseOrderReceivedIntegrationEvent` створює inbound рівно один раз (`PO-{id}`); повторна доставка не створює дубль `StockMovement`; `StockReturnService`/`StockReceiptService`/adjust/transfer публікують `StockLevelChangedIntegrationEvent` через сервісний outbox; скасування без коміту/повтор події не повертає зайве.
* [x] `InventoryMigrationParityTests`: кількості/суми/`max(Id)`/послідовності до і після копіювання збігаються; `scripts/verify-inventory-migration.sql` проходить; outbox/inbox-таблиці в `erp_inventory` створені. *(Виконано з задокументованим обмеженням: тест-контейнер будує схему через `MigrateAsync` (не процедура копіювання), тому клас стверджує існування bus-таблиць, identity-послідовності та виконуваність read-only запитів скрипта (3 facts); справжній паритет даних перевірено вручну скриптом на dev-БД.)*
* [ ] Регресія: усі наявні інтеграційні тести моноліту (`WebApplicationFactory<Program>`) зелені; smoke-набір із базовим URL gateway проходить (`/api/orders`, `/api/warehouses`, `/api/stocks`, `/api/finance/...`); `ERP.ArchitectureTests` (Stage 31) зелені, плюс правило `ERP.Gateway` без DbContext-ів і `ERP.Services.Inventory` без посилань на інші модулі.

---

## 📚 Документація та фінальна верифікація

* [ ] Оновити `README.md` + `README.ua.md`: архітектурна схема з gateway + Inventory, мапа портів (`7001/5001` gateway, `5100` моноліт, `5101` Inventory, `5010`/compose), команда запуску трьох процесів, створення/міграція `erp_inventory`, прапорці cutover/rollback і перехідне підключення моноліту до `erp_inventory`.
* [ ] Оновити `ERP.API.http`: базовий URL gateway, приклади Inventory-ендпоінтів через `/api/...` і `/api/v1/...`, health/export-приклади.
* [ ] ADR `Docs/ADR/0005-yarp-gateway.md` (YARP, маршрути, JWT/CORS/rate-limit/correlation, rollback-прапорець) і `Docs/ADR/0006-inventory-extraction.md` (чому Inventory перший, як копіювались дані, власний outbox сервісу, тимчасове спільне підключення моноліту до `erp_inventory`, критерії відкату).
* [ ] Оновити `ARCHITECTURE.md` і `Docs/Architecture/Context-Map.md`: `ERP.Gateway` (YARP) як точка входу, перший винесений сервіс `ERP.Services.Inventory` з власною БД `erp_inventory`, маршрутизація `/api/*` + `/api/v1/*`, Inventory як власник read-запитів, власний outbox, прапорці cutover/rollback.
* [ ] Ручний E2E:
  1. логін через gateway → токен;
  2. створити/оновити склад, скоригувати залишок, зробити трансфер → дані в `erp_inventory`, журнал рухів і export відповідають очікуванням;
  3. створити замовлення (моноліт через gateway) → Inventory списав залишок у `erp_inventory`, з'явився Outbound-рух; замовлення з кількістю більшою за залишок → 409 без зміни залишку;
  4. прийняти purchase order → inbound через сервіс/шинний consumer (`Reference=PO-{id}`), повторна доставка не дублює рух;
  5. скасувати замовлення → повернення через `InventoryOrderCancelledConsumer` (`Reference=ORD-{id}`), повторна подія не дублює;
  6. вимкнути Inventory-маршрут gateway (`Gateway:Routes:inventory:Enabled=false`) → UI працює через моноліт на тих самих даних (rollback), повернути прапорець;
  7. `dotnet test` (включно з architecture/gateway/inventory тестами), `ng test`, `ng build` — зелені.
* [ ] Викликати ревʼю-субагентів за `AGENTS.md`: `architect` (контракти/шина/outbox/DI), `security` (JWT/CORS/rate-limit/заголовки/секрети), `db-migrations` (міграції/копіювання/`erp_inventory`), `devops` (Dockerfile/compose/nginx/CI/нова csproj), `review`; за потреби `frontend` (лише перевірка сумісності, змін у `erp-frontend/` не планується).

---

## 🚫 Поза межами Stage 32

* Резервування залишків, `StockReserved`/`StockReservationFailed`, `OrderSubmitted`-saga і `OrderFulfillmentSaga` — Stage 33.
* Видалення legacy in-tx MediatR-хендлерів, D5 Phase 2 (перемикання `Messaging:Mode=Broker` за замовчуванням, 15 міжконтекстних хендлерів) — Stage 33.
* Виокремлення Sales/Finance/Analytics/Core/CRM/Delivery/Purchasing — Stage 33–34 (крім уже наявних модулів у монолозі).
* Видалення Inventory-коду та контролерів із моноліту — Stage 38.
* Kubernetes, повний Docker/CI-hardening, observability switch — Stage 35–37 (у Stage 32 лише мінімальні Dockerfile/compose/метрики для gateway/Inventory).
* Swagger aggregation/BFF, кешування/агрегація відповідей для UI.
* Міграція історичних даних понад поточний обсяг (архіви/партиції).
* Реальні carrier/ПРРО-API (лише наявні стаби в тестах).

---

## ✅ Критерії готовності

* [ ] `ERP.Gateway` маршрутизує `/api/*` і `/api/v1/*` між монолітом та `ERP.Services.Inventory` (поточні шляхи frontend і версіоновані аліаси); JWT, CORS, rate limit, correlation-id, health/metrics працюють; rollback-прапорець перемикає Inventory-маршрути на моноліт без перезбірки.
* [ ] `ERP.Services.Inventory` працює з власною БД `erp_inventory`; усі міграції (включно з MassTransit outbox) застосовані; дані перенесені й перевірені скриптом; послідовності/`__EFMigrationsHistory` коректні; моноліт на перехідний період дивиться в `erp_inventory` для legacy in-tx хендлерів (або узгоджене рішення, що виключає split-brain).
* [ ] Inventory обслуговує `/api/warehouses/*` і `/api/stocks/*` включно з read-запитами (`GET {warehouseId}`, `movements`, `movements/export`) без залежності від `ERP.Modules.Analytics`/`AnalyticsDbContext` і без `CoreDbContext`; відповіді/статуси/українські помилки паритетні колишнім.
* [ ] Inventory споживає `OrderCancelledIntegrationEvent`/`PurchaseOrderReceivedIntegrationEvent` і публікує `WarehouseChangedIntegrationEvent`/`StockLevelChangedIntegrationEvent` через власний outbox/шину; повторна доставка ідемпотентна; legacy in-tx хендлери збережені до Stage 33; core-журнал `core."OutboxMessages"` сервісом не використовується.
* [ ] UI «Склад», «Історія операцій», export, створення/скасування замовлення та приймання PO працюють через gateway без змін у frontend (`ApiService`/`config.js`/nginx-проксі на gateway).
* [ ] Health/ready/metrics/Swagger кожного процесу доступні; алерти на помилки маршрутизації/outbox lag/reconciliation налаштовані; є прапорець миттєвого відкату на моноліт.
* [ ] `dotnet test` (existing + gateway/inventory/architecture), `ng test`, `ng build` — зелені; README/`ERP.API.http`/ARCHITECTURE/Context-Map/ADR 0005–0006 оновлені; ревʼю-субагенти пройдені.
