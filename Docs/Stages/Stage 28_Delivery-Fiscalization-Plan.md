# 📋 План: Інтеграція з сервісами доставки та фіскалізації (Локальний ринок) (Stage 28)

Цей етап додає інтеграцію з українськими сервісами доставки (Нова Пошта / Укрпошта) для автоматичного створення ТТН і трекінг-статусів, а також з ПРРО (Checkbox, Вчасно.Каса) для фіскалізації чеків при оплаті замовлень.

> Джерело вимог: `Docs/Project upgrade plan_01.txt`, п. 4.2 «Інтеграція з сервісами доставки та фіскалізації (Локальний ринок)»:
> * API Нової Пошти / Укрпошти (автоматичне створення ТТН, трекінг статусів, який може тригерити перехід замовлення у статус Shipped);
> * Інтеграція з ПРРО (Checkbox, Вчасно.Каса) для фіскалізації чеків при переході замовлення у статус Paid.

> **Стан на старт (після Stage 27):** є замовлення (`sales."Orders"`) зі статусами `Pending`/`Paid`/`Shipped`/`Cancelled`; інвойси (Stage 19 Finance); генерація PDF/експорт файлів (Stage 27); немає жодної інтеграції з зовнішніми сервісами доставки або ПРРО, немає полів трекінг-номера в замовленні, немає фіскальних даних у оплаті. Усі тексти UI — українською; таблиці консистентні у світлій і темній темах.

---

## 🧭 Ключові рішення етапу

* **Доставка — окремий модуль `ERP.Modules.Delivery` (або частина Sales).** У проєкті модульний моноліт, тому доставка винесена у власну схему `delivery` із своїм `DbContext`, але може жити і в `SalesDbContext` як додаткові таблиці. Для зменшення зв'язку вибираємо окремий модуль з read-only посиланням на Sales.
* **ТТН створюється після оплати/відвантаження.** Кнопка «Створити ТТН» доступна для замовлення у статусі `Paid` (або `Pending` за бажанням менеджера). Після успішного створення у службі доставки замовленню додається `TrackingNumber` і посилання на ТТН.
* **Трекінг-статуси синхронізуються.** Адміністратор може натиснути «Оновити статус доставки», або sistemа періодично оптує статуси. Якщо трекінг стає «Доставлено» / «Отримано», замовлення може перейти у `Shipped` (за налаштуванням, тригериться вручну або автоматично).
* **ПРРО — чек при переході у `Paid`.** Коли замовлення переходить у `Paid`, система надсилає чек у ПРРО (Checkbox / Вчасно.Каса) та зберігає фіскальні дані (номер чек, фіскальний признак, посилання). Якщо ПРРО недоступна — помилка логується, замовлення не блокується (оплата всередині системи вже зафіксована); чек можна повторити пізніше.
* **Налаштування API-ключів.** Ключі Nova Poshta / Ukrposhta / Checkbox / Vchasno.Casa виносяться у `appsettings.json` + User Secrets; у тестах використовуються стаби (stub) HTTP-обробники, без реальних запитів.
* **Ідемпотентність.** Повторне створення ТТН для одного замовлення не дублює посаду; повторне виставлення чека не створює подвійного фіскального документа.
* **Українські тексти, доступи, темна тема.** Помилки інтеграції — українською; керування доставкою/фіскалізацією — `Admin`/`Manager`; таблиці консистентні у темній темі.

---

## 🏗 Крок 1. Бекенд: каркас модуля доставки (`ERP.Modules.Delivery`)

* [x] Створити class library `ERP.Modules.Delivery` (net10.0, nullable, implicit usings) з пакетами EF Core 10.0.12, `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.3, `MediatR` 14.2.0, `FluentValidation.DependencyInjectionExtensions`; посилання на `ERP.Core` і read-only `ERP.Modules.Sales`, `AssemblyMarker`.
* [x] Додати проєкт у `ModuloERP.slnx` і `ProjectReference` у `ERP.API`.
* [x] Створити `Data/DeliveryDbContext.cs`: `DbSet<DeliveryProvider>`, `DbSet<Shipment>`, `DbSet<ShipmentTracking>`; `HasDefaultSchema("delivery")`; `ApplyConfigurationsFromAssembly`.
* [x] Fluent-конфігурації: `numeric(14,2)` для вартості доставки, `HasConversion<string>()` для enum-статусів/поставщиків, унікальні індекси (`Shipments.TrackingNumber` де не null, `Shipments.OrderId`), індекси за датою/статусом.
* [x] Зареєструвати `DeliveryDbContext` у `DbContextExtension`, створити `DeliveryExtension.ConfigureDelivery()` (у Кроці 1 — лише валідатори; сервіси й typed `HttpClient` для API доставки — Крок 2) і викликати з `Program.cs`.
* [x] Додати `ERP.Modules.Delivery.AssemblyMarker` у `ConfigureMediatR()`.
* [x] Згенерувати міграцію `InitialDelivery` і застосувати її; оновити `TestFixture` (міграція `DeliveryDbContext` після `SalesDbContext`).
* [x] Оновити `Sales` (або `Delivery`) — додати в замовлення поля `TrackingNumber` (≤100), `ShippingProviderId?`, `ShippedAt?`, `DeliveryCost` (`numeric(14,2)`), `DeliveryStatus` (enum); міграція `SalesDbContext`.

---

## 🚚 Крок 2. Інтеграція з Нова Пошта / Укрпошта

> Сутності `DeliveryProvider`, `Shipment`, `ShipmentTracking` уже створені в Кроці 1
> (мінімальний набір) — нижче вони **розширюються** полями зі специфікації (друга
> міграція `DeliveryDbContext`), а не створюються заново.

* [x] Додати сутність `DeliveryProvider`: `Id`, `Code` (`NovaPoshta`/`UkrPoshta`), `Name`, `ApiUrl`, `ApiKey?`, `IsActive`, `CreatedAt`, `UpdatedAt`.
* [x] Додати сутність `Shipment`: `Id`, `OrderId` (унікальний), `ProviderId`, `ProviderShipmentId?` (ідентифікатор у сервісі доставки), `TrackingNumber` (≤100), `Status` (`Created`/`InTransit`/`Delivered`/`Exception`/`Cancelled`), `Cost` (`numeric(14,2)`), `Currency` (UAH), `CreatedAt`, `UpdatedAt`, `LastSyncedAt?`.
* [x] Додати сутність `ShipmentTracking`: `Id`, `ShipmentId`, `Status`, `StatusDescription` (≤500), `City?`, `Warehouse?`, `OccurredAt`, `CreatedAt` (append-only історія статусів).
* [x] Створити `INovaPoshtaApiService` / `IUkrposhtaApiService` (або загальну `IDeliveryApiService`) на `HttpClient`:
  * Нова Пошта: `GET`/`POST` на `https://api.novaposhta.ua/v2.0/json/` (CreateDocument, GetStatusDocuments, GetSearchSettlements тощо);
  * Укрпошта: відповідні методи API.
  * Таймаут 10 с, логування помилок, українські повідомлення при відмови.
* [x] `DeliveryService`:
  * `CreateShipmentAsync(orderId, providerId, senderCity, recipientCity, recipientAddress, recipientPhone, weight, cost)` — створює ТТН у зовнішньому API, зберігає `Shipment` і `ShipmentTracking`, оновлює замовлення (`TrackingNumber`, `ShippingProviderId`, `DeliveryStatus = Created`);
  * `SyncTrackingStatusAsync(shipmentId)` — запитує статус у API, додає рядок у `ShipmentTracking`, оновлює `Shipment.Status`; якщо статус «Доставлено» — опціонально тригерить `OrderStatusChangedCommittedEvent` (Shipped) через Sales/Outbox (Stage 23);
  * `SyncAllPendingAsync()` — фонова або ручна синхронізація всіх активних відвантажень.
* [x] `DeliveryController` (`/api/delivery/shipments`, `[Authorize(Roles = "Admin,Manager")]`):
  * `POST /api/delivery/shipments` — створити ТТН для замовлення;
  * `GET /api/delivery/shipments?orderId=&status=&providerId=&page=&pageSize=` — список；
  * `GET /api/delivery/shipments/{id}` — деталі з історією трекінгу;
  * `POST /api/delivery/shipments/{id}/sync` — оновити статус трекінгу;
  * `POST /api/delivery/sync-all` — синхронізація всіх активних відвантажень.
* [x] Валідатори: замовлення існує і не має вільного ТТН, провайдер активний, вага > 0, адреси/телефон одержувача обов'язкові, вартість ≥ 0; українські повідомлення.
* [x] Тести: stub-обробники HTTP (без реальних запитів до НоваПошта/Укрпошта), перевірка створення ТТН, синхронізація статусу, ідемпотентність, 401/403.

---

## 🧾 Крок 3. Інтеграція з ПРРО (Checkbox / Вчасно.Каса)

* [x] Додати сутність `FiscalReceipt`: `Id`, `OrderId` (унікальний), `Provider` (`Checkbox`/`VchasnoCasa`), `ReceiptNumber` (≤100), `FiscalSign?` (≤200), `Amount` (`numeric(14,2)`), `Status` (`Sent`/`Failed`/`Acknowledged`), `ErrorMessage?` (≤2000), `SentAt`, `UpdatedAt`; унікальний індекс `OrderId`. (Реалізовано в `ERP.Modules.Finance`: `ReceiptNumber?` — для `Failed`-чека номера ще немає.)
* [x] Створити `IFiscalProviderService` (реалізації `CheckboxFiscalService`, `VchasnoCasaFiscalService`) на `HttpClient`:
  * Checkbox: `POST` на `https://api.checkbox.ua/` (створення чека, отримання статусу);
  * Вчасно.Каса: відповідні методи API.
  * Таймаут 10 с, логування, українські повідомлення.
* [x] `FiscalService`:
  * `IssueReceiptAsync(orderId)` — надсилає чек у ПРРО при переході замовлення у `Paid`; зберігає `FiscalReceipt`; при помилці — статус `Failed` + `ErrorMessage`, не блокує замовлення;
  * `ReissueReceiptAsync(receiptId)` — повторна спроба для неуспішних чеків;
  * викликається з `SalesService.UpdateOrderStatusAsync` (або через Outbox/подію Stage 23) після коміту переходу в `Paid`. (Реалізовано через наявну `OrderStatusChangedCommittedEvent` у outbox — змін у Sales немає.)
* [x] `FiscalController` (`/api/fiscal/receipts`, `[Authorize(Roles = "Admin")]`):
  * `GET /api/fiscal/receipts?orderId=&status=&provider=&page=&pageSize=` — список чеків;
  * `POST /api/fiscal/receipts/{id}/reissue` — повторна відправка чека;
  * `GET /api/fiscal/receipts/{id}` — деталі чека.
* [x] Тести: stub-обробники HTTP, перевірка створення чека при оплаті, повторна відправка, обробка помилки ПРРО без блокування замовлення, 401/403.

---

## 🔌 Крок 4. Інтеграція з трекінгом та оплатою (Sales)

* [x] `SalesService.UpdateOrderStatusAsync`:
  * [x] при переході `Pending → Paid` — після коміту публікувати/поставити в Outbox подію для фіскалізації (`FiscalReceiptRequestedEvent`); (Виконано в межах Кроку 3: замість окремої події хендлер у `ERP.Modules.Finance` слухає наявну `OrderStatusChangedCommittedEvent` з фільтром `NewStatus == Paid` — Sales змін не потребує.)
  * [x] при переході `Paid → Shipped` — якщо є `TrackingNumber` і статус доставки «Доставлено», замовлення може перейти у `Shipped` (автоматично або вручну). (Виконано в Кроці 4: перехід у `Shipped` штампується `ShippedAt`. Автоматично: `DeliveryService.SyncTrackingStatusAsync` після коміту бачить «Delivered» і best-effort викликає `UpdateOrderStatusAsync(orderId, Shipped)` — не-Paid замовлення лишається недоторканим (лише лог), sync відповідь 200; ручний PATCH безумовний, як і раніше.)
* [x] `OrderCreatedEvent`/`OrderCommittedEvent` (Stage 19/21) можуть носити `DeliveryProviderId`/`DeliveryCost` для синхронізації з Delivery. (Рішення Кроку 4: не додаємо — під час створення замовлення ці поля завжди null/0, адже ТТН оформлюється пізніше (після `Paid`); якщо Крок 5 дозволить вказувати провайдера доставки і вартість при створенні, це буде зміна `CreateOrderDto`, а не подій.)
* [x] `OrderStatusChangedCommittedEvent` (Stage 21) — Delivery слухає перехід у `Shipped` для оновлення статусу відвантаження. (Виконано в Кроці 4: новий `ERP.Modules.Delivery/EventHandlers/OrderStatusChangedCommittedEventHandler` переводить відвантаження зі статусу `Created` в `InTransit` локально — без запитів до перевізника та без рядків `ShipmentTracking` (ця таблиця містить лише дані перевізника); жоден інший статус, крім `Created`, не чіпається (`InTransit`/`Delivered`/`Exception`/`Cancelled` — уже точні або термінальні), тож автоматичний шлях «Delivered → Shipped» не петляє.)
* [x] Усі публікації обгорнути в `try/catch` + `ILogger` — інтеграційні збої не ламають HTTP-відповідь Sales. (Аудит у Кроці 4: усі post-commit постановки в outbox (enqueue) уже обгорнуті try/catch + логування; in-transaction публікації (`OrderCreatedEvent`, `OrderCancelledEvent`) свідомо лишаються без обгортки — невдача там відкочує транзакцію замовлення (дизайн складу, AGENTS.md); Крок 4 нових публікацій не додає.)

---

## 🎨 Крок 5. Frontend: доставка та фіскалізація

* [x] `features/delivery/models/delivery.models.ts`: `Shipment`, `ShipmentTracking`, `DeliveryProvider`, `DeliveryStatus`, `ShipmentStatus` — camelCase, числові enum. (Реалізовано: `delivery.models.ts` містить `Shipment`/`ShipmentTracking`/`ShipmentStatus`/`DeliveryProvider`; `DeliveryStatus` — це Sales- side дзеркало, тому живе у `sales.models.ts` з нумерацією `None=0..Cancelled=5`, відмінною від delivery `ShipmentStatus` (`Created=0..Cancelled=4`).)
* [x] `features/delivery/services/delivery.ts`: `getShipments`, `getShipment`, `createShipment`, `syncTracking`, `syncAll`, `getProviders`.
* [x] `features/delivery/delivery.routes.ts`:
  * [x] `/delivery` → `ShipmentList`;
  * [x] `/delivery/:id` → `ShipmentDetails` (після статичних).
* [x] `app.routes.ts`: lazy `loadChildren` для `delivery`; sidebar `🚚 Доставка` після «Продажі». (Реалізовано з іконкою 📬: 🚚 вже зайнята «Закупівлями»; посилання видно `Admin`/`Manager` — як і ролі API.)
* [x] `ShipmentList`: таблиця з замовленням, провайдером, ТТН, статусом, вартістю, датою; кнопка «Створити ТТН» для замовлення у статусі `Paid`; кнопка «Оновити трекінг». (Реалізовано: «Створити ТТН» — модалка зі списком лише `Paid`-замовлень без існуючого `TrackingNumber` (бекендівський 409 — запасний павук); замість per-row «Оновити трекінг» — «Синхронізувати всі» (`sync-all`) у списку та синхронізація конкретної ТТН на сторінці деталей. Під час ручного E2E додано префілд із замовлення: `shippingProviderId` береться, лише якщо є в активному реєстрі перевізників, і `deliveryCost` сіється як редагована оцінка вартості; у списку замовлень додано рядок вартості доставки.)
* [x] `ShipmentDetails`: деталі ТТН, історія статустів трекінгу (таблиця), кнопка повторної синхронізації. (Виправлено під час ручного E2E 20.12.2026: описи статусів історії локалізуються — відомі коди перевізника показуються українською через `DeliveryStatusMapping.Localize` (перелік кодів — у таблиці `KnownStatusLabels`); довільний текст перевізника проходить без змін, сирий код лишається в лозі сервісу.)
* [x] `features/fiscal/models/fiscal.models.ts`: `FiscalReceipt`, `FiscalProvider`, `FiscalStatus`. (Реалізовано як `FiscalReceiptStatus` — ім'я дзеркалить бекенд-enum.)
* [x] `features/fiscal/services/fiscal.ts`: `getReceipts`, `getReceipt`, `reissueReceipt`.
* [x] `features/fiscal/fiscal.routes.ts`:
  * [x] `/fiscal` → `FiscalReceiptList` (лише `Admin`). (Реалізовано: `canActivate: [adminGuard]` на lazy-маршруті + посилання в sidebar лише для `Admin`; API enforce те саме.)
* [x] `FiscalReceiptList`: таблиця чеків (замовлення, сума, номер чек, фіскальний признак, статус, дата); кнопка «Повторна відправка» для `Failed`. (Реалізовано: кнопка «Перевідправити»; рядок `Failed` додатково показує `ErrorMessage`; повторна невдача провайдера = 200 з оновленим `Failed`-рядком → тост, не помилка форми.)
* [x] Інтеграція з `OrderCreate`/`OrderList`: при створенні замовлення можна вказати провайдера доставки і вартість; у списку замовлень показувати `TrackingNumber` і статус доставки; кнопка «Створити ТТН» у картці замовлення (`Paid`). (Реалізовано: `OrderCreate` — селект активних перевізників + поле вартості, обидва опціональні і надсилаються лише коли задані; `OrderList` — колонка «Доставка» (трек-номер + бейдж статусу або «—»), «Створити ТТН» лише для `Paid` без ТТН → `/delivery?orderId=X`. Ідентифікатор провайдера — plain memo без перевірки існування на боці Sales (архітектурний компроміс: cross-schema FK заборонено; `CreateShipmentAsync` перевалідовує провайдера).)
* [x] Темна тема: таблиці, модалки, бейджі статусів консистентні зі styling проєкту. (Усі нові сторінки — на `erp-*` токенах, без сирих палітр.)
* [x] Спеки на доставку та фіскалізацію (сервіси, списки, створення ТТН, синхронізація, повторна відправка чека).

---

## 🧪 План тестів

### Backend
* [x] `DeliveryShipmentTests`: створення ТТН (stub API), повторне створення для одного замовлення (ідемпотентність), список/фільтри, 401/403, неіснуюче замовлення → 404.
* [x] `DeliveryTrackingTests`: синхронізація статусу (stub API), додавання рядка `ShipmentTracking`, переході «Доставлено» → опціональний `Shipped` для замовлення.
* [x] `FiscalReceiptTests`: створення чека при оплаті (stub ПРРО), повторна відправка для `Failed`, обробка помилки ПРРО без блокування замовлення, список/фільтри, 401/403.
* [x] `DeliveryAuthTests`: анонім → 401; `WarehouseWorker` не має доступу до запису доставки/фіскалізації; `Admin`/`Manager` мають.
* [x] Усі тести — в колекції `integration`, дельта-підхід, унікальні префікси (`NP-`, `UK-`, `RCPT-`), без абсолютних COUNT; stub HTTP без реальних запитів.

### Frontend
* [x] Спеки на доставку: список відвантажень, створення ТТН, синхронізація трекінгу, деталі, бейджі статусів. (`delivery.spec`, `shipment-list.spec`, `shipment-details.spec`: фільтри, гварди повторних кліків, валідація, асинхронний deep-link `?orderId=`, 404/помилки завантаження.)
* [x] Спеки на фіскалізацію: список чеків, повторна відправка, порожній стан, помилки API. (`fiscal.spec`, `fiscal-receipt-list.spec`: фільтри, пагінація, реішю (успіх/повторна відмова 200/400), гвард in-flight, банер помилки.)
* [x] Існуючі sales/finance спеки проходять без змін. (Існуючі тести sales не змінені; `order-list.spec`/`order-create.spec` доповнені новими тестими колонки доставки та префілду.)
* [x] `ng test`, `ng build` — чисто; перевірити темну тему. (Усі нові компоненти на `erp-*` токенах — темна тема успадковується автоматично.)

---

## 📚 Документація та фінальна верифікація

* [x] Оновити `README.md`: Stages 1–28, схема `delivery` (`Shipments`, `ShipmentTracking`, `DeliveryProviders`), схема фіскальних чеків, нові ендпоінти `/api/delivery/*` і `/api/fiscal/*`, інтеграція Нова Пошта / Укрпошта / Checkbox / Вчасно.Каса, налаштування API-ключів, тести. (Оновлено також дзеркальний `README.ua.md` і `ARCHITECTURE.md`: модулі/схеми/залежності, потік № 10 «Доставка та фіскалізація», mermaid-діаграма, auth-матриця, обробка помилок `DeliveryApiException` → 502.)
* [x] Оновити `ERP.API.http`: приклади створення ТТН, синхронізація трекінгу, список чеків, повторна відправка чека. (Чотири приклади вже були додані в 28.2.x/28.3.x; тепер додатково приклад створення замовлення з опціональним префілдом доставки.)
* [x] Зафіксувати, що Stage 28 залежить від Stage 19 (інвойси/статуси замовлення), Stage 21 (OrderStatusChangedCommittedEvent), Stage 23 (Outbox для надійної доставки подій фіскалізації/трекінгу), але не вводить власних бізнес-правил оплати. (Буллет «Dependencies/Залежності» в секції Stage 28 в `README.md` і `README.ua.md`.)
* [x] Ручний E2E (усі 7 пунктів верифіковано 20.12.2026; пункти 1–6 — ручні сценарії в браузері проти стабів NP/UP/ПРРО + підтвердження в БД: замовлення #80 → `Shipped` + `ShippedAt` автоматично після «Доставлено», чек `Failed` → `Sent` після «Перевідправити», помилка ПРРО не блокує замовлення):
  1. Оплатити замовлення → статус `Paid`;
  2. Відкрити картку замовлення → кнопка «Створити ТТН» → ТТН створюється (stub), `TrackingNumber` з'являється;
  3. Оновити трекінг → статус «Доставлено» → замовлення може перейти у `Shipped`;
  4. При оплаті → чек надсилається у ПРРО (stub), `FiscalReceipt` зберігається;
  5. Повторна відправка чека → ідемпотентно;
  6. Помилка ПРРО → замовлення не блокується, чек у статусі `Failed`, можна повторити пізніше;
  7. Перевірити темну тему таблиць доставки та фіскалізації. (Виконано: візуальна перевірка в браузері + аудит — у шаблонах доставки/фіскалізації відсутня сира палітра, все на `erp-*` токенах.)
* [x] `dotnet test`, `ng test`, `ng build` — зелені; зафіксувати фактичний baseline після Stage 27. (Baseline наприкінці Stage 28: бекенд **344/344**, фронтенд **627/627** (74 файли), `ng build` чистий — повні сети прогнані 2026-12-18.)

---

## 🚫 Поза межами Stage 28

* Відображення реквізитів відправника/отримувача (міста, адреса, вага) на сторінці деталей ТТН: ці дані свідомо НЕ персистифікуються локально — `CreateShipmentAsync` пересилає їх перевізнику у створювальному запиті, а `Shipment` зберігає лише номер/статус/вартість/часові мітки (документ живе в системі перевізника). Рішення під час ручного E2E 20.12.2026.
* Друк ТТН/PDF transport documents (може бути додано до Stage 27 File Generation).
* Автоматичне створення замовлення у сервісі доставки без участі менеджера (вже є кнопка, але повна автоматизація — пізніше).
* Кур’єрське відстеження в реальному часі (WebSocket/push) — пізніші етапи.
* Повна фіскальна Звітність, звіт ПДВ, розрахунок з ПРРО за період — функціональне розширення бухгалтерії.
* Інтеграція з іншими службами доставки (Міст Експрес, Деливери тощо) — можна додати як нові `DeliveryProvider`.
* Самостійне оформлення доставки клієнтом у клієнтському порталі (порталу немає).

---

## ✅ Критерії готовності

* [x] Створено `ERP.Modules.Delivery` зі схемою `delivery` (`Shipments`, `ShipmentTracking`, `DeliveryProviders`) та міграцією `InitialDelivery`. (+ `AddDeliveryIntegrationFields` сіє двох перевізників.)
* [x] Додано поля трекінгу в замовлення (`TrackingNumber`, `ShippingProviderId`, `ShippedAt`, `DeliveryCost`, `DeliveryStatus`) та міграція `SalesDbContext`. (`AddDeliveryFieldsToOrders`.)
* [x] Інтеграція з Нова Пошта / Укрпошта: створення ТТН, синхронізація трекінгу, ідемпотентність, stub-тести без реальних API-запитів. (Loopback `HttpListener`-стаби; wire-контракти — задокументовані заготовки до отримання ключів.)
* [x] Інтеграція з ПРРО (Checkbox / Вчасно.Каса): чек при переході у `Paid`, повторна відправка, обробка помилок без блокування замовлення, stub-тести.
* [x] Ендпоінти `/api/delivery/*` (`Admin`/`Manager`) і `/api/fiscal/*` (`Admin`) працюють з українськими текстами помилок.
* [x] Фронтенд-сторінки `/delivery` і `/fiscal` з таблицями, модалками, бейджами статусів, темна тема консистентна. (Усі нові поверхні на `erp-*` токенах.)
* [x] Інтеграція з `Sales`: оплата → чек, створення ТТН → відвантаження → `Shipped`.
* [x] Усі backend і frontend тести зелені; `dotnet test`, `ng test`, `ng build` проходять. (344 / 627 / build green, 2026-12-18.)
* [x] `README.md` і `ERP.API.http` оновлено. (+ `README.ua.md`, `ARCHITECTURE.md`.)
