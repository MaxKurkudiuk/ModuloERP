# 📋 План: Модуль управління клієнтами (`ERP.Modules.CRM`)

Цей етап замінює тимчасове `jsonb`-поле `sales."Orders"."CustomerInfo"` повноцінною клієнтською базою, додає історію взаємодій, LTV/RFM-сегментацію, знижки та програму лояльності. Модуль іде за вже перевіреним шаблоном модульного моноліту: власна схема БД, власний `DbContext`, DTO + FluentValidation, контролери в `ERP.API`, lazy-loaded Angular-фіча та міжмодульна взаємодія через MediatR-події.

> Джерело вимог: `Docs/Project upgrade plan_01.txt`, п. «Модуль управління клієнтами (ERP.Modules.CRM)»:
> * заміна поточного поля `CustomerInfo` типу `jsonb` на повноцінну сутність клієнта (клієнтська база);
> * історія взаємодії з клієнтами, сегментація (LTV, RFM-аналіз), система знижок та лояльності.

> **Стан на старт (після Stage 20):** Sales зберігає клієнта лише як `jsonb`-рядок `CustomerInfo`, а фронтенд парсить із нього `name`/`phone`; окремої сутності клієнта, історії взаємодій, LTV/RFM, знижок і лояльності немає. Stage 19 уже публікує post-commit `OrderCommittedEvent`/`OrderCancelledCommittedEvent` (для Finance), Stage 20 додає закупівлі. У проєкті є `UiTable`, `UiModal`, `UiButton`, `UiInput`, `formatMoney`/`formatPhone`, сортування, палітра темної теми та інтеграційні тести на Testcontainers PostgreSQL. Усі тексти UI — українською.

---

## 🧭 Ключові рішення етапу

* **Окремий модуль і схема.** `ERP.Modules.CRM` → `CrmDbContext` зі схемою `crm`; таблиці `Customers`, `CustomerInteractions`, `CustomerOrders`, `LoyaltyAccounts`, `LoyaltyTransactions`, `DiscountRules`.
* **`CustomerInfo` більше не колонка Sales.** У `sales."Orders"` з'являються nullable `CustomerId` (для легасі-замовлень), снапшоти `CustomerName`/`CustomerPhone` та грошовий розклад `Subtotal`/`DiscountPercent`/`DiscountAmount`/`PointsRedeemed`/`PointsDiscountAmount`/`TotalAmount`. Після data-міграції колонка `CustomerInfo` видаляється.
* **Сумісність із Stage 19.** `OrderCommittedEvent` далі несе `CustomerInfo` як **серіалізований знімок** `{ name, phone }`, сформований із `CustomerName`/`CustomerPhone`; це потрібно Finance для історичного рахунку, але в БД Sales `jsonb` уже немає. `Invoice.CustomerInfo` у Finance лишається незалежним знімком.
* **Sales не посилається на CRM.** У `ERP.Core/Contracts` додається `ICustomerDirectory` + `OrderCustomerQuote`; CRM реалізує інтерфейс, а Sales споживає його через DI. Це зберігає напрямок залежностей без циклу.
* **CRM читає Sales лише для звірки.** `ERP.Modules.CRM` має read-only посилання на `ERP.Modules.Sales` (як Analytics/Finance) для `POST /api/crm/customers/reconcile` та перевірки легасі-даних. Записів у `sales` CRM не робить; основний потік оновлення метрик — події.
* **LTV — це фактичний дохід, а не сума всіх замовлень.** LTV/RFM рахуються лише за замовленнями у статусах `Paid`/`Shipped`; `Pending` показується окремо як pipeline. Тому Stage 21 додає post-commit `OrderStatusChangedCommittedEvent`; CRM слухає його, а `OrderCancelledCommittedEvent` залишається для Finance.
* **Проєкція замовлень у CRM.** `crm."CustomerOrders"` з унікальним `OrderId` зберігає суму, статус, дати, нараховані/використані бали. Це дає ідемпотентність метрик, LTV/RFM і можливість звірки без дублювання позицій замовлення.
* **Лояльність — це ledger.** `LoyaltyTransactions` — append-only журнал (`Earn`, `Redeem`, `ReverseEarn`, `RestoreRedeem`, `Adjust`, `Backfill`), унікальний за `(OrderId, Type)` для замовлень. Балі нараховуються після `Paid`/`Shipped`, а не при створенні `Pending`-замовлення.
* **Одна найвигідніша знижка.** Базовий відсоток залежить від рівня лояльності; активні `DiscountRule` можуть перекрити його, якщо дають більшу суму. Знижка й бали фіксуються в замовленні снапшотом, тому зміна правил не переписує історію.
* **Історія не видаляється.** Клієнти деактивуються/блокуються (`Active`/`Inactive`/`Blocked`), а взаємодії та замовлення лишаються. Фізичного `DELETE` клієнта немає.
* **Українські тексти, темна тема, доступи.** Усі повідомлення/лейбли — українською; таблиці, модалки, бейджі й порожні стани перевіряються у світлій і темній темах. Читання CRM — усі автентифіковані (потрібне для picker у Sales); керування — `Admin`/`Manager`; правила знижок і ручне коригування балів — `Admin`.

---

## 🏗 Крок 1. Бекенд: каркас модуля `ERP.Modules.CRM`

> ✅ **Крок 1 виконано** (2026-11-20, коміт `fcafd1f`): `dotnet build ModuloERP.slnx` чисто, міграцію `InitialCrm` застосовано до dev-БД, `dotnet test ERP.IntegrationTests` — 140/140, `detect-changes` — low risk.

* [x] Створити class library `ERP.Modules.CRM` (net10.0, nullable, implicit usings) з пакетами EF Core 10.0.12 + `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.3 + `MediatR` 14.2.0 + `FluentValidation.DependencyInjectionExtensions`; посилання на `ERP.Core` та read-only `ERP.Modules.Sales`, `AssemblyMarker`.
* [x] Додати проєкт у `ModuloERP.slnx` і `ProjectReference` у `ERP.API`.
* [x] Створити `Data/CrmDbContext.cs`: `DbSet<Customer>`, `CustomerInteractions`, `CustomerOrders`, `LoyaltyAccounts`, `LoyaltyTransactions`, `DiscountRules`; `HasDefaultSchema("crm")`; `ApplyConfigurationsFromAssembly`.
* [x] Fluent-конфігурації (відхилення: `DiscountRule.Value` — `numeric(14,2)` для обох типів, бо фіксована сума не влазить у `numeric(5,2)`; для `Percent` валідатор обмежує значення ≤ 100):
  * `numeric(14,2)` для грошей, `numeric(5,2)` для відсотків;
  * `HasConversion<string>()` для `CustomerStatus`, `InteractionType`, `LoyaltyTier`, `LoyaltyTransactionType`, `DiscountType`, `RfmSegment`, `OrderStatus` у `CustomerOrder`;
  * унікальні індекси: `Customers.Code`, фільтрований `Customers.Phone` (`IS NOT NULL`), фільтрований `Customers.Email` (`IS NOT NULL`), `LoyaltyAccounts.CustomerId`, `CustomerOrders.OrderId`, `LoyaltyTransactions (OrderId, Type)` з фільтром `OrderId IS NOT NULL`;
  * індекси для пошуку/фільтрів: `Customers.Name`, `Customers.Status`, `Customers.RfmSegment`, `Customers.TotalSpent`, `CustomerInteractions (CustomerId, OccurredAt)`, `CustomerOrders (CustomerId, RevenueAt)`, `DiscountRules (IsActive, Priority)`.
* [x] `Customer.Code` генерується послідовністю `crm."CustomerCodeSeq"` у форматі `CUS-000001` (default SQL у міграції), щоб код був стабільним і для backfill.
* [x] Додати `ERP.Core/Contracts/ICustomerDirectory.cs` та `OrderCustomerQuote`:
  ```csharp
  public interface ICustomerDirectory
  {
      Task<OrderCustomerQuote> GetForOrderAsync(
          int customerId, decimal subtotal, int redeemPoints,
          CancellationToken cancellationToken = default);
  }

  public sealed record OrderCustomerQuote(
      int CustomerId, string CustomerName, string CustomerPhone,
      string LoyaltyTier, decimal Subtotal,
      int? DiscountRuleId, string? DiscountRuleName,
      decimal DiscountPercent, decimal DiscountAmount,
      int PointsRedeemed, decimal PointsDiscountAmount,
      decimal TotalAmount);
  ```
* [x] У `ERP.Core/Events` розширити `OrderCommittedEvent` (Stage 19) полями `CustomerId`, `CustomerName`, `CustomerPhone`, `Subtotal`, `DiscountPercent`, `DiscountAmount`, `PointsRedeemed`, `PointsDiscountAmount`; додати `OrderStatusChangedCommittedEvent` (`OrderId`, `CustomerId?`, `OldStatus`, `NewStatus` як рядки, `TotalAmount`, `PointsRedeemed`, `ChangedAt`). `CustomerInfo` у `OrderCommittedEvent` лишити для Finance як серіалізований знімок. Якщо Stage 19 ще не реалізовано на момент старту — створити `OrderCommittedEvent`/`OrderCancelledCommittedEvent` у Core і публікувати їх після commit у Sales за тим самим принципом.
* [x] Додати `CrmOptions` (`Crm` у `appsettings.json`): `PointsPerHundred=1`, `MaxRedeemPercent=20`, `SegmentRefreshEnabled=true`, `SegmentRefreshHours=24`; у тестах `SegmentRefreshEnabled=false`.
* [x] Зареєструвати `CrmDbContext` у `DbContextExtension`; створити `CrmExtension.ConfigureCrm()` (у Кроці 1 — `CrmOptions` + сканування валідаторів; сервіси, `ICustomerDirectory` → `CustomerDirectory` і hosted refresh — у кроках 2–5) і викликати з `Program.cs`.
* [x] Додати `ERP.Modules.CRM.AssemblyMarker` у `ConfigureMediatR()`.
* [x] Згенерувати й застосувати міграцію **до** міграції Sales:
  ```bash
  dotnet ef migrations add InitialCrm --context CrmDbContext --project ERP.Modules.CRM --startup-project ERP.API --output-dir Data/Migrations
  dotnet ef database update --context CrmDbContext --project ERP.Modules.CRM --startup-project ERP.API
  ```
* [x] `TestFixture`: міграції `CoreDbContext`, `InventoryDbContext`, **`CrmDbContext`**, `SalesDbContext` (CRM — перед Sales, бо Sales-міграція звертається до `crm`-таблиць); вимкнути фоновий refresh у тестах.

---

## 👤 Крок 2. Бекенд: клієнтська база та історія взаємодій

> ✅ **Крок 2 виконано** (2026-11-21): `dotnet build` чисто, `dotnet test ERP.IntegrationTests` — 154/154 (14 нових), `has-pending-model-changes` — змін моделі немає (міграція не потрібна), `detect-changes` — low risk. Дубль телефону/email віддає **409** через новий `DuplicateResourceException` (middleware), а Postgres `23505` перетворюється на той самий 409. `quote`, `points/adjust`, `recalculate-metrics`, `reconcile` відкладено до кроків 4–5 (потрібні сервіси лояльності/знижок/метрик).

* [x] Сутність `Customer` (створено в Кроці 1): `Id`, `Code` (`CUS-{sequence:D6}`), `Name` (≤200, обов'язкове), `Phone` (≤32, нормалізований), `Email` (≤200), `Address` (≤500), `Notes` (≤1000), `Status`, `OrdersCount`, `TotalSpent`, `PipelineAmount`, `FirstOrderAt?`, `LastOrderAt?`, `RfmScore` (3 символи, напр. `555`), `RfmSegment`, `CreatedAt`, `UpdatedAt`.
* [x] Сутність `CustomerInteraction` (створено в Кроці 1): `Id`, `CustomerId`, `Type` (`Call`/`Email`/`Meeting`/`Note`/`Complaint`), `Subject` (≤200), `Notes` (≤2000), `OccurredAt` (UTC), `CreatedBy` (≤256), `CreatedAt`. Append-only: редагування/видалення не передбачені.
* [x] `PhoneNormalizer`: приймає `0XX…`, `+380…`, `380…`, розділювачі; приводить український номер до `+380XXXXXXXXX`; порожній/некоректний телефон для нових клієнтів — помилка валідації. Унікальність — за нормалізованим значенням; для легасі без телефону `Phone = null`.
* [x] DTO: `CreateCustomerDto`, `UpdateCustomerDto`, `CustomerListDto`, `CustomerDetailsDto`, `CustomerQuery`, `CreateInteractionDto`, `InteractionDto`, `PagedResult<T>` (локальний, за зразком Inventory). Відхилення: один `SaveCustomerDto` на POST і PUT (як `SaveSupplierDto`), плюс `UpdateCustomerStatusDto` і `LoyaltyLedgerDto`.
* [x] `CustomerService`:
  * створення клієнта + одразу `LoyaltyAccount` (`Bronze`, 0 балів) в одній транзакції;
  * оновлення профілю, перевірка унікальності нормалізованого телефону/email (email — lower-case);
  * зміна статусу `Active`/`Inactive`/`Blocked` (blocked клієнт не може оформити замовлення);
  * пошук за `Name`/`Code`/`Phone`/`Email`, фільтри `status`, `tier`, `rfmSegment`, сортування за ім'ям/LTV/останнім замовленням;
  * картка клієнта з метриками, лояльністю та поточним відсотком знижки (метрики й лояльність — у Кроці 2; поточний відсоток знижки — у Кроці 4).
* [x] `CustomersController` (у Кроці 2 — список/картка, створення/редагування, статус, взаємодії та читання ledger; `quote`, `points/adjust`, `recalculate-metrics`, `reconcile` — у кроках 4–5):
  * `GET /api/crm/customers` — paged search/filter (читання — усі автентифіковані, щоб Sales picker працював і для `WarehouseWorker`);
  * `GET /api/crm/customers/{id}` — картка;
  * `POST /api/crm/customers`, `PUT /api/crm/customers/{id}` — `Admin`/`Manager`;
  * `PATCH /api/crm/customers/{id}/status` — `Admin`/`Manager`;
  * `GET /api/crm/customers/{id}/interactions` — історія (новіші спочатку);
  * `POST /api/crm/customers/{id}/interactions` — `Admin`/`Manager`;
  * `GET /api/crm/customers/{id}/loyalty` — ledger балів;
  * `POST /api/crm/customers/{id}/points/adjust` — `Admin`, обов'язкова причина;
  * `POST /api/crm/customers/{id}/quote` — preview знижки/балів для Sales;
  * `POST /api/crm/customers/recalculate-metrics` — `Admin`, перерахунок RFM для всіх клієнтів;
  * `POST /api/crm/customers/reconcile` — `Admin`, звірка `CustomerOrders` із `sales.Orders` (read-only), перерахунок метрик; розбіжності балів лише логуються, ручне коригування — через `points/adjust`.
* [x] Валідатори: ім'я обов'язкове, телефон обов'язковий і коректний, email формат, довжини полів, `OccurredAt` не з майбутнього (допуск на часові зони), причина коригування балів обов'язкова. Українські повідомлення.
* [x] `DELETE` клієнта не додавати; деактивація — через `PATCH /status`. Історія замовлень/взаємодій не зникає.

---

## ✅ Крок 3. Бекенд: заміна `CustomerInfo` у Sales та data-міграція

* [x] У `Order` видалити `CustomerInfo`; додати `CustomerId` (`int?` — лише для легасі), `CustomerName` (≤200), `CustomerPhone` (≤32), `Subtotal`, `DiscountPercent`, `DiscountAmount`, `PointsRedeemed`, `PointsDiscountAmount`, `TotalAmount`; усі грошові поля — `numeric(10,2)`.
* [x] `OrderConfiguration`: прибрати jsonb-конфігурацію; додати індекси `CustomerId`, `CreatedAt`; снапшоти не nullable (для нових замовлень), `CustomerId` nullable лише для легасі.
* [x] `CreateOrderDto`: замінити `CustomerInfo` на `CustomerId` (`[Range(1, int.MaxValue)]`) + `RedeemPoints` (`[Range(0, int.MaxValue)]`, default 0). `CreateOrderValidator`: клієнт обов'язковий, бали ≥ 0, позиції/склад — як раніше.
* [x] `OrderDetailsDto`: `CustomerId?`, `CustomerName`, `CustomerPhone`, `Subtotal`, `DiscountPercent`, `DiscountAmount`, `PointsRedeemed`, `PointsDiscountAmount`, `TotalAmount`; `CustomerInfo` видалити.
* [x] `ISalesService.GetOrdersAsync(int? customerId = null)`; `OrdersController.GET /api/orders?customerId=` передає фільтр; `GetOrderAsync` повертає нову картку.
* [x] `SalesService`:
  * після групування позицій і цін рахує `Subtotal`;
  * викликає `ICustomerDirectory.GetForOrderAsync(dto.CustomerId, subtotal, dto.RedeemPoints)`; використовує `CustomerName`/`CustomerPhone`, знижку, бали й `TotalAmount` із quote;
  * зберігає снапшоти та розклад сум;
  * `OrderCreatedEvent` для Inventory — без змін;
  * після `CommitAsync` публікує `OrderCommittedEvent` з `CustomerId`, сумами, балами та `CustomerInfo = JsonSerializer.Serialize(new { name, phone })` для Finance (у `try/catch` + `ILogger`);
  * `UpdateOrderStatusAsync` після коміту публікує `OrderStatusChangedCommittedEvent` (для CRM) та, як у Stage 19, `OrderCancelledCommittedEvent` (для Finance/Inventory); невдала публікація не робить 500.
* [x] Створити міграцію `ReplaceCustomerInfoWithCrm` у `SalesDbContext`:
  * додати нові колонки;
  * best-effort backfill із `CustomerInfo`: ключі `name`/`Name`, `phone`/`Phone`, `address`/`Address`; нормалізувати телефон; злити дублікати за нормалізованим телефоном, за його відсутності — за ім'ям; для повністю порожніх даних створити `Клієнт #<orderId>`;
  * вставити `crm."Customers"`, `crm."CustomerOrders"` (статус, сума, `RevenueAt` лише для `Paid`/`Shipped` = `CreatedAt`, `PointsEarned = floor(TotalAmount/100)` лише для `Paid`/`Shipped`, для `Pending`/`Cancelled` — 0), `crm."LoyaltyAccounts"` (баланс/`TotalEarned` = сума `PointsEarned` доходних замовлень) і один `Backfill`-запис у `crm."LoyaltyTransactions"` для клієнтів із нарахованими балами;
  * заповнити `CustomerId`, `CustomerName`, `CustomerPhone`, `Subtotal = TotalAmount`, `DiscountAmount = 0`, `DiscountPercent = 0`, `PointsRedeemed = 0`, `PointsDiscountAmount = 0`;
  * перерахувати `OrdersCount`/`TotalSpent`/`PipelineAmount`/`FirstOrderAt`/`LastOrderAt`; RFM-сегмент виставити `New` і після міграції викликати recalculate-ендпоінт;
  * **після backfill видалити `CustomerInfo`**;
  * `Down`: повернути `CustomerInfo` і заповнити `{"name":..., "phone":...}` зі снапшотів (best-effort), не видаляючи CRM-дані.
* [x] Порядок міграцій у README/dev: `CrmDbContext` → `SalesDbContext`; у `TestFixture` — CRM перед Sales. Інакше Sales-міграція не знайде `crm`-таблиці.
* [x] Оновити `ERP.API.http` і всі бекенд-тести, які ще передають `customerInfo`; новий контракт — `customerId` + `redeemPoints`.

---

## ✅ Крок 4. Бекенд: LTV, RFM, рівні лояльності, бали та знижки

* [x] Сутність `CustomerOrder` (створено в Кроці 1): `Id`, `OrderId` (унікальний), `CustomerId`, `TotalAmount`, `Status` (`OrderStatus`), `OrderedAt`, `RevenueAt?`, `CancelledAt?`, `PointsEarned`, `PointsRedeemed`, `CreatedAt`, `UpdatedAt`. Позиції замовлення не дублюються — лише сума/статус для CRM-метрик.
* [x] Сутність `LoyaltyAccount` (створено в Кроці 1; замість видаленого в Npgsql 9+ `UseXminAsConcurrencyToken` — shadow-властивість `Property<uint>("xmin").IsRowVersion()`, колонка в DDL не створюється): `Id`, `CustomerId` (унікальний), `PointsBalance`, `Tier`, `TotalEarned`, `TotalRedeemed`, `UpdatedAt`; concurrency — через системну колонку `xmin` (див. вище), без CLR-властивості `RowVersion`.
* [x] Сутність `LoyaltyTransaction` (створено в Кроці 1): `Id`, `CustomerId`, `OrderId?`, `Type`, `Points` (додатне число), `Reason` (≤500), `CreatedAt`; унікальність `(OrderId, Type)` для непорожнього `OrderId`.
* [x] Сутність `DiscountRule` (створено в Кроці 1): `Id`, `Name` (≤200), `Type` (`Percent`/`Fixed`), `Value`, `AppliesToTier?`, `AppliesToSegment?`, `MinOrderAmount?`, `ValidFrom?`, `ValidTo?`, `Priority`, `IsActive`, `CreatedAt`, `UpdatedAt`.
* [x] `LoyaltyTierCatalog` (константи або `CrmOptions`):
  | Tier | LTV (UAH) | Базовий дисконт |
  |---|---:|---:|
  | Bronze | 0 | 0% |
  | Silver | 10 000 | 3% |
  | Gold | 50 000 | 5% |
  | Platinum | 150 000 | 7% |
* [x] `DiscountService.ResolveAsync(customer, subtotal)`:
  * базовий відсоток — за `LoyaltyTier`;
  * активні правила, що збігаються за tier/segment/мінімальною сумою та датами;
  * обрати найбільшу суму знижки; при рівності — вищий `Priority`, потім новіший `Id`;
  * обмежити знижку сумою `subtotal`; повернути `DiscountRuleId`/`Name`, відсоток і суму.
* [x] `LoyaltyService` (Крок 4: `Adjust` + `LoyaltyMath`; `Earn`/`Redeem`/`RestoreRedeem`/`ReverseEarn` підключаються обробниками в Кроці 5):
  * нарахування: `floor(TotalAmount / 100) * PointsPerHundred` при першому переході в `Paid`/`Shipped`;
  * використання: `1 бал = 1 UAH`, максимум `20%` від `Subtotal`, не більше балансу й залишку після знижки;
  * `Redeem`-бали резервуються при створенні замовлення, `RestoreRedeem` — при скасуванні; `Earn`/`ReverseEarn` — при появі/скасуванні доходу;
  * ручне коригування `Admin` — `Adjust` з причиною;
  * усі зміни — в одній транзакції з ledger; баланс не переписується без транзакції;
  * `LoyaltyAccount` має `xmin`-concurrency; обробники роблять до 3 retry, а при конкурентному списанні балів списують доступний залишок і логують різницю (замовлення не відкочується через гонку quote).
* [x] `CustomerDirectory` (реалізація `ICustomerDirectory`):
  * знайти клієнта + `LoyaltyAccount`; якщо акаунта немає — фолбек `Bronze`/0 **без запису** (quote лишається read-only; рядок створює `CreateCustomerAsync`/`Adjust`);
  * `Inactive`/`Blocked` → доменна помилка з українським текстом;
  * порахувати знижку через `DiscountService`, бали через `LoyaltyService`;
  * повернути `OrderCustomerQuote`; якщо клієнта немає — `KeyNotFoundException`.
* [x] `POST /api/crm/customers/{id}/quote` повертає той самий quote для live-preview у Sales (без запису в БД).
* [x] `DiscountRulesController` (`/api/crm/discount-rules`):
  * `GET` — `Admin`/`Manager`; `POST`/`PUT/{id}`/`DELETE/{id}` — `Admin`;
  * `DELETE` — м'яка деактивація (`IsActive=false`), не фізичне видалення;
  * валідатори: назва, тип, `Value > 0`, для `Percent` — ≤ 100, `MinOrderAmount ≥ 0`, коректні дати, `Priority ≥ 0`, tier/segment з відомого переліку.
* [x] DTO для правил, quote, ledger, рівнів; сервіс повертає українські назви/коди для UI.

---

## ✅ Крок 5. Бекенд: обробники подій, метрики та RFM

* [x] `OrderCommittedEventHandler` (`INotificationHandler<OrderCommittedEvent>`):
  * ігнорувати `CustomerId = null` (легасі);
  * викликати спільний `EnsureCustomerOrderAsync`: якщо `CustomerOrders.OrderId` уже є — не перезаписувати статус, але гарантувати одноразове резервування `PointsRedeemed`;
  * інакше створити `CustomerOrder` зі статусом `Pending`, сумою, `PointsRedeemed`;
  * зарезервувати використані бали (`Redeem`), якщо вони ще не списані;
  * перерахувати метрики клієнта (Pending у LTV не входить, але `PipelineAmount` — так);
  * зберегти в одній транзакції CRM.
* [x] `OrderStatusChangedCommittedEventHandler`:
  * викликати той самий `EnsureCustomerOrderAsync` (подія статусу може прийти раніше за committed; проєкція й резервування балів не повинні загубитися);
  * `Pending → Paid/Shipped`: зафіксувати `RevenueAt`, нарахувати бали один раз (`Earn`), перерахувати LTV/RFM/tier;
  * `Paid → Shipped`: лише оновити статус, без повторного нарахування;
  * `→ Cancelled`: відмітити `CancelledAt`, повернути резервовані бали (`RestoreRedeem`), скасувати нараховані (`ReverseEarn`), перерахувати метрики/tier; повторний/невідповідний перехід — no-op;
  * `OrderCancelledCommittedEvent` CRM **не** обробляє, щоб не подвоїти реверс (він лишається для Finance).
* [x] `CustomerMetricsService.RecalculateAsync(customerId)`:
  * `OrdersCount` = кількість `Paid`/`Shipped`;
  * `TotalSpent`/LTV = сума `Paid`/`Shipped`;
  * `PipelineAmount` = сума `Pending`;
  * `FirstOrderAt`/`LastOrderAt` — за `RevenueAt`;
  * `RfmScore`/`RfmSegment` — за таблицею нижче;
  * tier — за LTV; зберегти `Customer` + `LoyaltyAccount`.
* [x] RFM-пороги (константи або `CrmOptions`):
  * Recency: ≤30 днів = 5, ≤60 = 4, ≤90 = 3, ≤180 = 2, інакше/немає доходу = 1;
  * Frequency (кількість `Paid`/`Shipped`): ≥10 = 5, ≥5 = 4, ≥3 = 3, ≥2 = 2, інакше = 1;
  * Monetary (LTV): ≥100 000 = 5, ≥50 000 = 4, ≥20 000 = 3, ≥5 000 = 2, інакше = 1.
* [x] Сегменти (`RfmSegment`, стабільні англійські ключі; українські лейбли — на фронтенді):
  * `New` — 0 доходних замовлень;
  * `Champions` — R≥4, F≥4, M≥4;
  * `Loyal` — R≥3 і F≥3;
  * `Potential` — R≥4 (але не Champions/Loyal);
  * `AtRisk` — R≤2 і F≥3;
  * `Lost` — R≤2 і F≤2;
  * `Regular` — решта.
* [x] `CrmMetricsBackgroundService`: раз на `Crm:SegmentRefreshHours` перераховує сегменти всіх клієнтів (recency старіє без подій); `Crm:SegmentRefreshEnabled=false` у тестах. `POST /api/crm/customers/recalculate-metrics` — ручний запуск для Admin.
* [x] `CustomerReconciliationService` (Admin): read-only читає `sales.Orders` з `CustomerId`, оновлює/створює `CustomerOrders`, виправляє статуси/дати, перераховує метрики; не переписує ledger, лише логує розбіжності для ручного `points/adjust`.
* [x] Після застосування міграції на dev-БД один раз виконати `POST /api/crm/customers/recalculate-metrics`, щоб легасі-клієнти отримали коректні RFM-сегменти.
* [x] Обробники мають бути стійкими: не кидати 500 через відсутнього клієнта/повторну подію; логувати й завершувати no-op. Post-commit збій не повинен ламати HTTP-відповідь Sales.

---

## 🎨 Крок 6. Фронтенд: моделі, сервіс, роутинг і навігація

* [x] `features/crm/models/crm.models.ts`: `Customer`, `CustomerDetails`, `CustomerQuery`, `CustomerStatus`, `LoyaltyTier`, `RfmSegment`, `CustomerInteraction`, `InteractionType`, `LoyaltyAccount`, `LoyaltyTransaction`, `DiscountRule`, `DiscountType`, `CustomerQuote`, `PagedResult<T>` — camelCase; `CustomerStatus`/`LoyaltyTier`/`InteractionType`/`DiscountType` — числові enum (бекенд без `JsonStringEnumConverter`), `RfmSegment` — рядковий стабільний ключ (`New`/`Champions`/…); коментарі-посилання на C# DTO.
* [x] `features/crm/services/crm.ts` через `inject(ApiService)`: `getCustomers`, `getCustomer`, `createCustomer`, `updateCustomer`, `updateStatus`, `getInteractions`, `addInteraction`, `getLoyalty`, `adjustPoints`, `getQuote`, `getDiscountRules`, `createDiscountRule`, `updateDiscountRule`, `deactivateDiscountRule`, `recalculateMetrics`, `reconcile` (+ `getLoyaltyTiers` і `recalculateCustomerMetrics` для дзеркала решти ендпоінтів).
* [x] `features/crm/crm.routes.ts`:
  * `/crm` → `CustomerList`;
  * `/crm/discounts` → `DiscountList` (лише Admin; route guard або приховування пункту);
  * `/crm/:id` → `CustomerDetails` (маршрут `:id` — після статичних).
* [x] `app.routes.ts`: lazy `loadChildren` для `crm`; sidebar `👥 Клієнти` після «Продажі» (+ Admin-only `🎫 Знижки`).
* [x] Shared `format.ts`: використати `formatCurrency` зі Stage 19 (UAH/USD/EUR/PLN); `formatPhone` — для відображення нормалізованих номерів; `formatMoney` лишити для наявних сторінок.
* [x] `CustomerPicker` (компонент у CRM, імпортується Sales): пошук клієнта за ім'ям/телефоном/кодом, вибір, показ tier/поточного дисконту/балансу балів, кнопка «Створити клієнта» (для Admin/Manager), обробка `409` дубля телефону.

> ✅ **Крок 6 виконано** (2026-11-25): `npx ng build` чисто (lazy chunk `crm` присутній), `npx ng test --watch=false` — 48 файлів / 351 тест (28 нових у `features/crm`). Додано `crm-labels.ts` з українськими підписами/бейджами для всіх CRM-enum і `CrmService.getLoyaltyTiers()`, щоб UI не дублював пороги tier. Пункт «Знижки» в sidebar видно лише Admin; API лишається справжнім охоронцем (як у Purchasing/Finance). Сторінки створені як каркаси — тіла наповнять кроки 7–8. `format.ts` уже містив `formatCurrency`/`formatPhone`, змін не потребував.

---

## 👥 Крок 7. Фронтенд: список і картка клієнта

* [x] `CustomerList`: пошук, фільтри `status`/`tier`/`rfmSegment`, таблиця в стилі `OrderList` (код, ім'я, телефон, tier, RFM, кількість замовлень, LTV, останнє замовлення, статус) з переходом на картку; кнопка «Додати клієнта».
* [x] Модалка створення/редагування: ім'я, телефон (маска), email, адреса, нотатки; клієнтська валідація дзеркалить бекенд; після створення — тост і перехід/оновлення списку.
* [x] `CustomerDetails`:
  * шапка: ім'я, код, статус, tier, RFM-сегмент, LTV, кількість замовлень, баланс балів, останнє замовлення;
  * контактна картка та нотатки;
  * дії: редагувати, змінити статус, скоригувати бали (Admin), перерахувати метрики (Admin), додати взаємодію;
  * блок «Історія взаємодій» — timeline із типами/датами/автором; модалка додавання;
  * блок «Замовлення» — `GET /api/orders?customerId=...` (номер, дата, сума, статус, знижка/бали); без дублювання позицій у CRM;
  * блок «Лояльність» — ledger балів і поточна tier-знижка.
* [x] Порожні стани, скелетони/інлайн-помилки, підтвердження деактивації/блокування; після зміни статусу оновлювати картку й список.
* [x] Спеки: рендер, пошук/фільтри, створення/редагування, валідація, статус, timeline, ledger, порожній стан, помилки.

> ✅ **Крок 7 виконано** (2026-11-25): `npx ng build` чисто, `npx ng test --watch=false` — 51 файл / 383 тести (було 48/351). Форма створення/редагування винесена в спільний `customer-form-modal` (використовують і список, і картка) і дзеркалить `SaveCustomerValidator`; телефон — маска `formatPhone`/`validateUkrainianPhone`, дубль phone/email показує `detail` з 409. Історія замовлень читається через новий `SalesService.getCustomerOrders` і `CustomerOrderRow` (підмножина `OrderDetailsDto`), щоб не чіпати `OrderDetails`/`order-list` до кроку 9. Додано `formatDateTime` і підписані бали ledger у `crm-labels`. Бекенд не змінювався.

---

## 🏷️ Крок 8. Фронтенд: правила знижок

* [x] `DiscountList` (Admin): таблиця «Назва», «Тип», «Значення», «Tier», «Сегмент», «Мін. сума», «Період», «Пріоритет», «Стан»; створення/редагування/деактивація.
* [x] Модалка: тип (відсоток/фіксована сума), значення, tier/segment (опційно), мін. сума, дати, пріоритет, активність; валідація (відсоток ≤ 100, дати, сума).
* [x] Показати на картці клієнта, яка знижка зараз діє (tier або правило). Preview у Sales перенесено в крок 9 разом із quote під час оформлення замовлення.
* [x] Спеки: рендер, створення/редагування, деактивація, валідація, порожній стан, read-only для Manager (API лишається справжнім guard-ом).

> ✅ **Крок 8 виконано** (2026-11-26): `npx ng build` чисто, `npx ng test --watch=false` — 52 файли / 402 тести (було 51/383). `DiscountList` — unpaged таблиця (ендпоінт віддає всі правила, відсортовані за пріоритетом), одна колонка «Стан» замість «Активне»: `discountRuleState` згортає `isActive` + вікно в `active`/`scheduled`/`expired`/`inactive`. Дати у формі — `type="date"`; `ValidFrom` надсилається як початок локальної доби, `ValidTo` — як `23:59:59.999`, щоб вибраний останній день був включний. Валідатори групи `percentOver100`/`validToBeforeFrom` показуються одразу (Save вимкнений на `form.invalid`, тож touched-only текст був би недосяжним). Реактивація — повний `PUT` зі значеннями рядка та `isActive: true` (DELETE ідемпотентний і лише вимикає). Manager бачить таблицю read-only з бурштиновим банером; запит правил на картці клієнта робиться лише для Admin/Manager. Нові хелпери `discountRuleState`/`discountRuleStateLabel`/`discountRuleStateBadgeClass`/`discountRuleValueLabel`/`discountRulePeriodLabel` у `crm-labels.ts` і `formatDate` у `shared/utils/format.ts`. Бекенд не змінювався.

---

## 🛒 Крок 9. Фронтенд: інтеграція CRM із Sales

* [x] `sales.models.ts`: `OrderDetails` — `customerId?`, `customerName`, `customerPhone`, `subtotal`, `discountPercent`, `discountAmount`, `pointsRedeemed`, `pointsDiscountAmount`, `totalAmount`; `CreateOrderRequest` — `customerId`, `redeemPoints`, `items`, `warehouseId`. Видалити `customerInfo`.
* [x] `SalesService.getOrders(customerId?)` — query `customerId`; `OrderList` викликає без аргументу, картка клієнта — з `customerId`.
* [x] `OrderCreate`:
  * замінити поля `customerName`/`customerPhone` на `CustomerPicker` + `customerId` control;
  * показувати tier, базову знижку, баланс балів, LTV обраного клієнта;
  * додати `redeemPoints` (не більше балансу/20% — підказка з quote);
  * на зміну клієнта/суми/балів викликати `POST /api/crm/customers/{id}/quote` і показувати `Subtotal`, знижку, знижку балами, `Total`;
  * блокувати збереження без активного клієнта; back-end усе одно перераховує quote авторитетно;
  * quick-create клієнта через `CustomerPicker` для Admin/Manager; після створення — автовибір.
* [x] `OrderList`: прибрати `parseCustomer`/`customerInfo`; показувати `customerName`/`customerPhone` зі снапшотів, у розгорнутому рядку — `Subtotal`, знижку, бали, `Total`; телефон форматувати через `formatPhone`.
* [x] `OrderCreate`/`OrderList` спеки: picker, quote, бали, snapshots, discount breakdown, помилки клієнта/дубля телефону, порожній стан.
* [x] Перевірити, що старі легасі-замовлення з `customerId = null` показують `—`/снапшот і не ламають список.

> ✅ **Крок 9 виконано** (2026-11-27): `npx ng build` чисто, `npx ng test --watch=false` — 52 файли / 416 тестів (було 52/402). `OrderDetails` тепер несе CRM-снапшот і розбивку сум; `CustomerOrderRow` і `customerInfo` видалені, картка клієнта читає `getOrders(customerId)`. `OrderCreate` — `CustomerPicker` (`id="order-customer"`), `redeemPoints`, live-quote з `debounceTime(300)` + `switchMap`, підказка `maxRedeemablePoints` і кламп введених балів; збереження заблоковане без `Active`-клієнта, 409 лишає повідомлення про залишки, інші помилки йдуть через `readErrorMessage`. `OrderList` показує снапшот імені/телефону (через `formatPhone`) та в розгорнутому рядку — `Проміжна сума`/знижку/бали/`До сплати`; легасі-рядки (`customerId = null`) дають `—` і позначку. Спеки `fakeAsync` замінено на реальні таймери (у проєкті не підключений `zone.js/testing`). Бекенд не змінювався.

---

## 🔐 Крок 10. Ролі, документація та фінальна верифікація

* [x] Доступ:
  * читання CRM (`GET customers`, `GET customer`, interactions, quote) — усі автентифіковані (потрібно для Sales picker);
  * створення/редагування клієнтів, статуси, взаємодії — `Admin`/`Manager`;
  * правила знижок — читання `Admin`/`Manager`, запис `Admin`;
  * ручне коригування балів, recalculate/reconcile — `Admin`;
  * анонім — 401. Додати інтеграційні тести 401/403.
* [x] Оновити `README.md`: Stages 1–21, схема `crm` (таблиці/призначення), зміни `sales."Orders"`, порядок міграцій `CRM → Sales`, нові ендпоінти, події `OrderCommittedEvent`/`OrderStatusChangedCommittedEvent`, LTV/RFM/tier/points, тести.
* [x] `ERP.API.http` — приклади: створення клієнта, пошук, картка, взаємодія, quote, points adjust, discount rules, замовлення з `customerId`/`redeemPoints`, `GET /orders?customerId=`.
* [x] Перевірити темну тему й мобільну ширину для всіх нових таблиць, модалок, timeline, бейджів tier/RFM/статусів і розгорнутих рядків замовлень.
* [x] `dotnet test` — усі інтеграційні тести; `ng test` — усі спеки; `ng build` — чисто, lazy-chunk `crm` присутній.
* [x] Ручний E2E:
  1. створити клієнта → оформити замовлення з picker → перевірити снапшот і `Subtotal`/`Total`;
  2. оплатити/відвантажити → LTV/RFM/tier/бали оновилися; `Pending` не входить у LTV;
  3. скасувати оплачене → LTV/бали/tier повернулися, історія лишилася;
  4. застосувати правило знижки/знижку tier і використати бали → суми збігаються з quote;
  5. додати взаємодію, змінити статус клієнта, перевірити блокування нового замовлення;
  6. перевірити легасі-замовлення після міграції (клієнт/телефон/сума збережені, `CustomerInfo` відсутня).

> ✅ **Крок 10 виконано** (2026-11-27; ручний E2E — 2026-11-28): матриця доступу вже відповідала плану (класовий `[Authorize]` на `CustomersController`/`LoyaltyController`, `Admin,Manager` на `DiscountRulesController`, точкові `Admin` на points/recalculate/reconcile), тож додано лише `CrmAuthTests` (4 тести: анонім 401 на 13 маршрутах; `WarehouseWorker` читає picker-дані, але 403 на всі записи й правила; `Manager` створює клієнтів і читає правила, але 403 на Admin-дії; `Admin` керує правилами, балами, метриками й reconcile). README оновлено до Stage 21 (схема `crm`, зміни `sales."Orders"`, порядок міграцій, CRM-ендпоінти, події/обробники, LTV/RFM/tier/points, `ConfigureCrm`, 222/416 тестів), `ERP.API.http` отримав CRM-секцію. Темна тема/мобільність перевірені статично: усі таблиці в `erp-table-wrap`, модалки `w-full` з `p-4`, сітки `sm:`/`lg:`, бейджі лише через `erp-badge--*`. Верифікація: `dotnet test` — 222/222, `npx ng test --watch=false` — 52 файли / 416 тестів, `npx ng build` чисто з lazy-chunk `crm-routes`. Ручний E2E-чекліст пройдено (2026-11-28) на живому UI: створення клієнта → замовлення з picker → оплата/відвантаження (LTV/RFM/tier/бали) → скасування оплаченого (відкат LTV/балів/tier, історія збережена) → правило знижки + tier-знижка + бали збігаються з quote → взаємодія/зміна статусу блокує нове замовлення → легасі-замовлення читається після міграції; ті самі сценарії покриті HTTP-тестами.

---

## 🧪 План тестів (backend)

* [x] `CrmCustomerTests`: створення/оновлення/пошук, нормалізація телефону, дубль телефону/email, валідація, `Active`/`Inactive`/`Blocked`, 401/403.
* [x] `CrmInteractionTests`: додавання/список взаємодій, сортування, автор із JWT, валідація, відсутній клієнт → 404.
* [x] `CrmDiscountTests`: базовий tier-дисконт; правило краще/гірше за tier; `MinOrderAmount`, дати, tier/segment, `Priority`; quote для нового/лояльного клієнта; обмеження балів 20% і балансом.
* [x] `CrmLoyaltyTests`: створення замовлення резервує бали; `Paid`/`Shipped` нараховує один раз; `Paid → Shipped` не дублює; скасування `Pending` повертає бали; скасування `Paid` повертає бали й знімає нараховані; повторні події не дублюють ledger; tier змінюється за LTV; ручне коригування.
* [x] `CrmMetricsTests`: LTV не включає `Pending`/`Cancelled`; `PipelineAmount` включає `Pending`; RFM-пороги й сегменти (`New`/`Champions`/`Loyal`/`AtRisk`/`Lost`); recalculate-ендпоінт; фоновий refresh вимкнений у тестах.
* [x] `CrmReconciliationTests`: `POST /reconcile` створює пропущений `CustomerOrder` і перераховує метрики; не змінює ledger; 403 для Manager.
* [x] `SalesCustomerTests` (реалізовано як `CrmSalesOrderTests`): замовлення без `customerId` → 400; blocked/inactive → 400; успішне замовлення зберігає снапшот і суми; `GET /orders?customerId=` фільтрує; `OrderDetailsDto` не містить `customerInfo`; легасі-замовлення з `customerId = null` читається.
* [x] `CrmAuthTests`: 401 без токена; 403 для `WarehouseWorker` на запис; читання picker доступне.
* [x] Усі тести — у колекції `integration`, дельта-підхід, унікальні префікси (`CUS-`, `SKU-CRM-`), без абсолютних COUNT; фоновий refresh сегментів вимкнений.
* [x] Frontend: сервіс (URL/методи), список/картка клієнта, timeline, правила знижок, picker, quote/бали в `OrderCreate`, snapshots у `OrderList`.

---

## 🚫 Поза межами Stage 21

* Маркетингові кампанії, email/SMS-розсилки, тригери, A/B-тести, промокоди/купонні коди.
* Клієнтський портал, самообслуговування, публічний API, чат/омніканальні взаємодії.
* Декілька контактних осіб/B2B-ієрархія, договори, сегменти за довільними правилами, конструктор сегментів.
* Імпорт/експорт клієнтів, злиття дублікатів, масове очищення, GDPR-анонімізація та згоди.
* Прогнозний LTV/ML-скоринг, credit limit, дебіторка, автоматичні нагадування.
* Складні правила накопичення/спалення балів, кешбек, подарункові сертифікати, реферальна програма.
* Ручне перевизначення знижки менеджером, індивідуальні ціни клієнта, повернення/рекламації як CRM-процес.
* PDF-картки клієнта, вкладення файлів, повний audit-журнал змін профілю (поза межами; є лише історія взаємодій і ledger).

---

## ✅ Критерії готовності

* [x] `sales."Orders"."CustomerInfo"` (jsonb) фізично видалено; легасі-замовлення мають `CustomerId`/снапшоти, нові — обов'язкового клієнта з CRM.
* [x] Клієнтська база працює через UI: створення, редагування, пошук, статуси, картка, історія взаємодій.
* [x] Замовлення створюється з picker, знижкою/балами; снапшоти та `Subtotal`/`Discount`/`Points`/`Total` збігаються з quote.
* [x] LTV/RFM рахуються лише за `Paid`/`Shipped`; скасування коректно повертає LTV/tier/бали; `Pending` видно як pipeline.
* [x] Tier-знижки, правила знижок і бали працюють; усі зміни балів мають ledger-запис.
* [x] Ролі й доступи перевірені; всі нові сторінки/таблиці консистентні у світлій і темній темах.
* [x] `dotnet test`, `ng test`, `ng build` зелені; міграції `InitialCrm` + `ReplaceCustomerInfoWithCrm` застосовані до dev-БД у правильному порядку.

> ✅ **Готовність підтверджено (2026-11-28).** Автоматично: `dotnet test ERP.IntegrationTests` — 222/222; `npx ng test --watch=false` — 52 файли / 416 тестів; `npx ng build` — чисто з lazy-chunk `crm-routes`. Ручний E2E на живому UI: створення клієнта → замовлення з picker → оплата/відвантаження → скасування оплаченого → правила/tier/бали проти quote → взаємодія й блокування статусом → легасі-замовлення. Dev-БД (`erp_postgres_db`): у `public."__EFMigrationsHistory"` присутні `20261120142153_InitialCrm` і `20261122083632_ReplaceCustomerInfoWithCrm` (CRM раніше за Sales); `sales."Orders"` має 16 колонок без `CustomerInfo`, 4/4 рядків із `CustomerId`, `CustomerName`/`CustomerPhone` — NOT NULL. Тему/мобільність перевірено статично: таблиці в `erp-table-wrap`, модалки `w-full` у `p-4`, сітки `sm:`/`lg:`, бейджі через `erp-badge--*`.
