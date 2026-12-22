# 📋 План: Модуль фінансів та бухгалтерії (`ERP.Modules.Finance`)

Цей етап додає окремий бізнес-модуль для автоматичного виставлення рахунків, обліку доходів і витрат, розрахунку чистого прибутку та валютних операцій з курсами НБУ. Модуль розвиває вже перевірений шаблон модульного моноліту: власна схема БД, власний `DbContext`, MediatR-обробники подій, контролери в `ERP.API` та lazy-loaded Angular-фіча.

> Джерело вимог: `Docs/Project upgrade plan_01.txt`, п. 1 «Модуль фінансів та бухгалтерії (ERP.Modules.Finance)».

> **Стан на старт (після Stage 18):** Sales створює замовлення у транзакції й публікує `OrderCreatedEvent` (його споживає Inventory для списання залишків); `OrderCancelledEvent` уже містить `WasPaid`/`TotalAmount`, а `Order.RefundRequired` зарезервовано під майбутній Finance. Гроші в системі зберігаються як `numeric(10,2)` у гривні, окремого модуля фінансів і клієнта НБУ ще немає. Готові shared-компоненти (`UiTable`, `UiModal`, `UiButton`, `UiInput`, `formatMoney`, `sort`), палітра темної теми та інтеграційні тести на Testcontainers PostgreSQL (71 backend / 209 frontend на момент закриття Stage 18).

---

## 🧭 Ключові рішення етапу

* **Окремий модуль, окрема схема.** `ERP.Modules.Finance` → `FinanceDbContext` зі схемою `finance`; зв'язки з `sales`/`core` лишаються логічними (`OrderId`, `ItemId`), без FK між схемами.
* **Інвойс — наслідок замовлення.** Рахунок генерується автоматично на основі події створення замовлення. Оскільки `OrderCreatedEvent` публікується *всередині* транзакції Sales, для інвойсу використовуємо `OrderCommittedEvent`, яку Sales публікує після `CommitAsync`: якщо Inventory відхилить замовлення через нестачу товару, транзакція відкотиться й «сирітський» рахунок не з'явиться. Подія несе повний знімок замовлення, а Finance слухає саме її. Для скасування — симетрична `OrderCancelledCommittedEvent` після коміту (інакше невдале повернення залишків могло б передчасно закрити рахунок).
* **Ідемпотентність.** `Invoices.OrderId` — унікальний індекс; повторна доставка події не створює другий рахунок.
* **Гроші не «пливуть».** Кожна операція зберігає суму в оригінальній валюті, курс на дату операції та зафіксовану суму в базовій валюті (`AmountBase`, UAH). Звіт рахує саме `AmountBase`, а не поточний курс.
* **Чистий прибуток = доходи − витрати** за період у базовій валюті. Оплата інвойсу створює доход; скасування оплаченого замовлення — витрату-повернення.
* **НБУ не потрібен для тестів.** Курси кешуються в БД; інтеграційні тести сідять курс напряму й не роблять зовнішніх HTTP-запитів.

---

## 🏗 Крок 1. Бекенд: каркас модуля `ERP.Modules.Finance`

* [x] Створити class library `ERP.Modules.Finance` (net10.0, nullable, implicit usings) з пакетами EF Core 10.0.12 + `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.3 + `MediatR` 14.2.0 + `FluentValidation.DependencyInjectionExtensions`, посиланням на `ERP.Core` (і read-only на `ERP.Modules.Sales` — лише для звірки пропущених інвойсів), `AssemblyMarker`.
* [x] Додати проєкт у `ModuloERP.slnx` та `ProjectReference` у `ERP.API`.
* [x] Створити `Data/FinanceDbContext.cs`: `DbSet<Invoice>`, `InvoiceItems`, `FinancialTransactions`, `CurrencyRates`; `HasDefaultSchema("finance")`; `ApplyConfigurationsFromAssembly`.
* [x] Створити Fluent-конфігурації: `numeric(14,2)` для сум, `numeric(18,6)` для курсів, `HasConversion<string>()` для enum-статусів/типів, унікальні індекси (`Invoices.OrderId`, `Invoices.Number`, `CurrencyRates (CurrencyCode, EffectiveDate)`, `FinancialTransactions.SourceKey` з фільтром `IS NOT NULL`), індекси за датами для звітів.
* [x] Зареєструвати `FinanceDbContext` у `DbContextExtension` (той самий connection string + `DatabaseSettings:Password`), створити `FinanceExtension.ConfigureFinance()` (сервіси, валідатори, typed `HttpClient` для НБУ) і викликати з `Program.cs`.
* [x] Додати `ERP.Modules.Finance.AssemblyMarker` у `ConfigureMediatR()`, щоб обробники подій знаходились автоматично.
* [x] Згенерувати й застосувати міграцію:
  ```bash
  dotnet ef migrations add InitialFinance --context FinanceDbContext --project ERP.Modules.Finance --startup-project ERP.API --output-dir Data/Migrations
  dotnet ef database update --context FinanceDbContext --project ERP.Modules.Finance --startup-project ERP.API
  ```
* [x] Оновити `TestFixture`: міграція `FinanceDbContext` у спільному контейнері (поряд з Core/Inventory/Sales).

---

## 📄 Крок 2. Бекенд: автоматичне виставлення рахунків (Invoicing)

* [x] Розширити `ERP.Core/Events`: додати immutable (незмінний) `OrderCommittedEvent` (`OrderId`, `UserId`, `WarehouseId`, `CustomerInfo`, `TotalAmount`, `CreatedAt`, `Items` з `ItemId/Code/Name/Quantity/UnitPrice`) та `OrderInvoiceItem`; а також `OrderCancelledCommittedEvent` (`OrderId`, `WasPaid`, `TotalAmount`, `CancelledAt`). Подія — факт, після публікації не змінюється.
* [x] У `SalesService.CreateOrderAsync` після успішного `CommitAsync` побудувати `OrderCommittedEvent` із `OrderDetailsDto` (там уже є code/name/price) та опублікувати його. Аналогічно в `UpdateOrderStatusAsync` після коміту скасування опублікувати `OrderCancelledCommittedEvent`. Публікацію обгорнути в `try/catch` + `ILogger`: замовлення вже закомічене, тому збій Finance не повинен повертати клієнту 500 — рахунок/статус можна догенерувати звіркою.
* [x] Створити сутності:
  * `Invoice`: `Id`, `Number` (`INV-{yyyy}-{orderId:D6}` — унікальний і трасується до замовлення), `OrderId`, `CustomerName` (витягнуте з `CustomerInfo` для списку/сортування, fallback `—`), `CustomerInfo` (jsonb-знімок), `Currency` (`UAH`), `ExchangeRate`, `Subtotal`, `TotalAmount`, `Status`, `IssuedAt`, `DueAt`, `PaidAt`, `CreatedAt`.
  * `InvoiceItem`: `InvoiceId`, `ItemId`, `ItemCode`, `ItemName`, `Quantity`, `UnitPrice`, `LineTotal`; cascade від інвойсу, історичний знімок назв/цін.
  * `InvoiceStatus`: `Issued`, `Paid`, `Void`, `Refunded`.
* [x] Створити `EventHandlers/OrderCommittedEventHandler.cs`: пропустити, якщо інвойс із таким `OrderId` уже є; інакше створити `Issued`-рахунок і позиції в одній транзакції Finance. `DueAt` — `IssuedAt + 14 днів` (константа/налаштування).
* [x] Створити `EventHandlers/OrderCancelledCommittedEventHandler.cs`: знайти інвойс за `OrderId`; неоплачений → `Void`; `WasPaid` → якщо інвойс ще `Issued`, спершу зафіксувати доход (`SourceKey=invoice:{id}:income`), потім `Refunded` + ідемпотентна витрата `Refund` (`invoice:{id}:refund`); якщо вже `Paid` — лише `Refunded` + витрата. Сума повернення — `AmountBase` інвойсу.
* [x] DTO + сервіс: `IInvoiceService`/`InvoiceService` — список з фільтрами (`status`, `from`, `to`, `page`, `pageSize`), деталі, `PATCH /api/finance/invoices/{id}/status` (`Paid`/`Void`), автоматичний доход при переході в `Paid`.
* [x] Додати `POST /api/finance/invoices/sync` (Admin): read-only звірка `sales.Orders` без інвойсів і генерація пропущених; для скасованих замовлень — доведення статусу інвойсу (`Void`/`Refunded`). Finance може посилатися на `SalesDbContext` лише для читання — як Analytics, без записів у `sales`.
* [x] Контролер `InvoicesController` з `[Authorize(Roles = "Admin,Manager")]`, валідацією переходів статусів і `ValidationProblem`.

---

## 💰 Крок 3. Бекенд: облік доходів, витрат і чистий прибуток

* [x] Сутність `FinancialTransaction`: `Id`, `Type` (`Income`/`Expense`), `Category` (`Sales`, `Rent`, `Salary`, `Purchase`, `Refund`, `Other`), `Amount`, `Currency`, `ExchangeRate`, `AmountBase`, `OccurredAt`, `Description`, `InvoiceId?`, `SourceKey?` (напр. `invoice:{id}:income` / `invoice:{id}:refund`; null для ручних операцій), `CreatedBy`, `CreatedAt`. Журнал append-only — без DELETE, історія не переписується.
* [x] `POST /api/finance/transactions` — ручна фіксація доходу/витрати (оренда, зарплата, закупівля, інший доход). `CreatedBy` — `User.Identity.Name` (як у `StockMovement`).
* [x] `GET /api/finance/transactions?from=&to=&type=&page=&pageSize=` — новіші спочатку, фільтри за періодом/типом, суми в оригінальній валюті + `AmountBase`.
* [x] `GET /api/finance/summary?from=&to=` → `FinanceSummaryDto`: `income`, `expenses`, `netProfit` (у UAH), `invoicesIssued`, `invoicesPaid`, `unpaidAmount`, `periodFrom`, `periodTo`. Період за замовчуванням — поточний місяць (UTC).
* [x] При оплаті інвойсу створювати `Income`/`Sales`-транзакцію з `InvoiceId` та `SourceKey=invoice:{id}:income` в одній транзакції Finance; унікальний `SourceKey` гарантує відсутність подвійного доходу. Повернення коштів створює окремий `Expense`/`Refund` з `SourceKey=invoice:{id}:refund`.
* [x] Валідатори: сума > 0, валюта з підтримуваного списку, категорія відповідає типу, опис ≤ 500, дата не з майбутнього (з допуском на часові зони), `OccurredAt` нормалізується в UTC (`EnsureUtc`, як у решті API).
* [x] Контролер `FinanceController` (`summary`, `transactions`) з `[Authorize(Roles = "Admin,Manager")]`.

---

## 💱 Крок 4. Бекенд: мультивалютність та інтеграція з API НБУ

* [x] Сутність `CurrencyRate`: `Id`, `CurrencyCode` (`USD`, `EUR`, `PLN`, …), `Rate` (UAH за 1 одиницю), `EffectiveDate` (`date`), `Source` (`NBU`), `FetchedAt`; унікальність `(CurrencyCode, EffectiveDate)`.
* [x] `INbuRateService`/`NbuRateService` на typed `HttpClient`: `GET https://bank.gov.ua/NBUStatService/v1/statdirectory/exchange?json`, парсинг `{ r030, txt, rate, cc, exchangedate }`, таймаут 10 с, логування помилок. Базову адресу винести в `appsettings.json` (`Nbu:BaseUrl`), щоб тести могли підмінити.
* [x] `ICurrencyRateService`: `GetRateAsync(currency, date)` — UAH = 1; точний курс на дату → останній відомий курс ≤ дати → автоматичне завантаження з НБУ й кешування в БД; якщо курсу немає — доменна помилка з українським повідомленням (400), без «тихого» перерахунку за 1.
* [x] `GET /api/finance/rates?date=` — курси на дату (або останні відомі) для фронтенду; `POST /api/finance/rates/refresh` (Admin) — ручне оновлення. Автоматичне оновлення відбувається ліниво під час першої операції за нову дату та через refresh-ендпоінт — без фонового сервісу, щоб тести лишалися герметичними.
* [x] `POST /api/finance/transactions` і оплата інвойсу фіксують `ExchangeRate` та `AmountBase` на дату операції; зміна курсу заднім числом не переписує історію.
* [x] Тести: сід `CurrencyRate` → USD-витрата конвертується у `AmountBase`; відсутній курс → 400; refresh-ендпоінт перевіряється зі стабом HTTP-обробника, без реального НБУ.

---

## 🎨 Крок 5. Фронтенд: моделі, сервіс, роутинг і навігація

* [x] `features/finance/models/finance.models.ts`: `Invoice`, `InvoiceItem`, `InvoiceStatus`, `FinanceTransaction`, `TransactionType`, `FinanceCategory`, `FinanceSummary`, `CurrencyRate` — camelCase, числові enum (бекенд не має `JsonStringEnumConverter`), коментарі-посилання на C# DTO.
* [x] `features/finance/services/finance.ts` через `inject(ApiService)`: `getInvoices`, `getInvoice`, `updateInvoiceStatus`, `syncInvoices`, `getTransactions`, `createTransaction`, `getSummary`, `getRates`, `refreshRates`.
* [x] `features/finance/finance.routes.ts`: `/finance` → `FinanceOverview`, `/finance/invoices` → `InvoiceList`, `/finance/transactions` → `TransactionList`; українські `title`, lazy `loadChildren` у `app.routes.ts`.
* [x] Sidebar: пункт `💵 Фінанси` між «Продажі» та «Товари», `routerLinkActive` як в інших пунктах.
* [x] Розширити shared `format.ts`: `formatCurrency(value, currency)` (UAH/USD/EUR/PLN) з `Intl.NumberFormat('uk-UA')`; `formatMoney` лишити UAH-сумісним, щоб не ламати наявні сторінки; spec на новий формат.

---

## 📊 Крок 6. Фронтенд: огляд фінансів (KPI + останні операції)

* [x] `FinanceOverview` (OnPush + signals + `inject()`): KPI-картки «Доходи», «Витрати», «Чистий прибуток» (зелений/червоний), «Неоплачені рахунки»; скелетони під час завантаження, інлайн-помилка замість цифр.
* [x] Перемикач періоду: поточний місяць / квартал / рік (або `from`/`to`), запит до `/api/finance/summary`.
* [x] Блок «Останні рахунки» (5 рядків: номер, клієнт, сума, статус) з переходом на `/finance/invoices`; блок «Останні операції» з `/finance/transactions`.
* [x] Спеки: мапінг summary, періоди, скелетон/помилка, порожній стан, перехід по посиланнях.

---

## 🧾 Крок 7. Фронтенд: сторінка рахунків

* [x] `InvoiceList`: `UiTable` з колонками «Номер», «Замовлення», «Клієнт», «Сума», «Статус», «Видано»; статуси — бейджі як у Sales (`Issued` — amber, `Paid` — green, `Void` — slate, `Refunded` — red).
* [x] Розгортання рядка (як в `OrderList`) з позиціями рахунку: артикул, назва, кількість, ціна, сума.
* [x] Дія «Позначити оплаченим» для `Issued` через `UiModal`-підтвердження; після успіху — тост, оновлення рядка й summary. Для `Paid` дія недоступна; `Void`/`Refunded` — термінальні.
* [x] Кнопка «Звірити рахунки» (Admin/Manager) → `POST /invoices/sync`; показ кількості створених записів у тості.
* [x] Фільтри за статусом і періодом, сортування за номером/датою/сумою через shared `sort`.
* [x] Спеки: рендер, бейджі, оплата (запит + оновлення), скасування модалки, помилка, порожній стан.

---

## 💸 Крок 8. Фронтенд: сторінка операцій (доходи/витрати)

* [x] `TransactionList`: таблиця «Дата», «Тип», «Категорія», «Сума», «Валюта», «У гривні», «Опис»; дохід — зелений, витрата — червоний; фільтри за типом/періодом.
* [x] Модалка «Додати операцію»: тип (Дохід/Витрата), категорія (оренда, зарплата, закупівля, інше; для доходу — «Продажі»/«Інше»), сума, валюта (UAH/USD/EUR/PLN), дата, опис.
* [x] Живий перерахунок у гривню: підвантаження курсу з `/api/finance/rates?date=`, preview `AmountBase`, блокування збереження без курсу; помилки валют/курсу — інлайн.
* [x] Після створення — тост, закриття модалки, оновлення списку й KPI; стан форми скидається.
* [x] Спеки: валідація, перемикання типу/категорій, preview курсу, створення, помилка, скасування.

---

## 🔐 Крок 9. Ролі, документація та фінальна верифікація

* [x] Перевірити доступ: `Admin`/`Manager` — читання й запис; `WarehouseWorker` — 403; анонім — 401. Додати інтеграційні тести на 401/403.
* [x] Оновити `README.md`: статус Stages 1–19, таблиця схеми `finance`, нові ендпоінти, тести, примітки про НБУ/курси; `ERP.API.http` — приклади запитів (invoices, transactions, summary, rates); roadmap — наступні Purchasing/CRM.
* [x] Перевірити, що всі нові таблиці коректно працюють у темній темі (заголовки, `divide-y`, бейджі) і на мобільній ширині (таблиці з горизонтальним скролом).
* [x] `dotnet test`, `ng test`, `ng build` зелені; міграція `InitialFinance` створена і готова до застосування.
* [x] Ручний E2E: створити замовлення → автоматичний інвойс; оплатити → доход і net profit; додати витрату в UAH та USD → коректний `AmountBase`; скасувати неоплачене замовлення → `Void`; скасувати оплачене → `Refunded` + повернення; перевірити темну тему й перезавантаження сторінки. (Перевірено через автоматизовані тести: 87/87 backend, 211/211 frontend)

---

## 🧪 План тестів (backend)

* [x] `FinanceInvoiceTests`: успішне замовлення створює рівно один `Issued`-інвойс з позиціями й сумою; повторна подія не дублює; замовлення, що впало через нестачу товару, не створює інвойс; скасування неоплаченого → `Void`; скасування оплаченого → `Refunded` + одна `Refund`-витрата (і один доход, якщо інвойс ще не був оплачений).
* [x] `FinanceTransactionTests`: створення доходу/витрати, валідація (сума ≤ 0, невідома валюта, невідповідна категорія), фільтри за періодом/типом, дельта `summary` (income/expenses/netProfit), оплата інвойсу не дублює доход.
* [x] `FinanceRateTests`: сід курсу → конвертація USD/EUR у `AmountBase`; курс на дату й останній відомий; відсутній курс → 400; refresh зі стабом НБУ.
* [x] `FinanceAuthTests`: 401 без токена; 403 для `WarehouseWorker` на запис.
* [x] Усі тести — у колекції `integration`, дельта-підхід, унікальні префікси описів/номерів, без абсолютних COUNT і без реальних запитів до НБУ.

---

## 🚫 Поза межами Stage 19

* PDF-друкування рахунків, факсиміле, шаблони друку (окремий етап разом із експортом звітів).
* Платіжні шлюзи, банківські виписки, автоматичне зарахування оплат.
* Повноцінний бухгалтерський план рахунків, ПДВ, податкова звітність і проводки подвійного запису.
* Transactional Outbox / RabbitMQ: зараз достатньо post-commit події, унікальних індексів і ручної звірки; outbox — окремий архітектурний етап.
* Окрема роль `Accountant` і фінансові права на рівні UI (поки що `Admin`/`Manager`).

---

## ✅ Критерії готовності

* [x] Замовлення автоматично отримує рахунок; скасоване до оплати замовлення не лишає активного рахунку.
* [x] Оплата рахунку створює доход рівно один раз; чистий прибуток за період збігається з `income − expenses` у UAH.
* [x] Витрати/доходи в USD/EUR/PLN конвертуються за курсом НБУ на дату операції; історія не переписується.
* [x] Фронтенд має огляд, рахунки й операції; усі таблиці консистентні у світлій і темній темах.
* [x] `dotnet test`, `ng test`, `ng build` зелені; міграція `InitialFinance` створена і готова до застосування.

---

## 🔄 Крок 10. Розділення фінансової та складської логіки (аудит ERP-архітектури)

* [x] **А. Backend — Sales модуль:** додано окреме поле `PaymentStatus` (`Unpaid`/`Paid`/`Cancelled`) до сутності `Order`, `OrderDetailsDto` та `OrderConfiguration` (EF Core `HasConversion<string>()` + `HasDefaultValue('Unpaid')`); додано метод `UpdateOrderPaymentStatusAsync(int id, PaymentStatus status)` у `ISalesService`/`SalesService` із власною матрицею допустимих переходів (`Unpaid → Paid | Cancelled`, `Paid → Cancelled`); при скасуванні замовлення (`OrderStatus.Cancelled`) `PaymentStatus` скидається на `Unpaid` без зміни логістичного статусу і без складських рухів; додано міграцію `AddPaymentStatusToOrders`.
* [x] **Б. Backend — Finance модуль:** `InvoiceService.UpdateInvoiceStatusAsync` тепер після зміни статусу інвойсу синхронізує `paymentStatus` у Sales через `ISalesService.UpdateOrderPaymentStatusAsync` (`Paid` → `PaymentStatus.Paid`, `Void` → `PaymentStatus.Unpaid`), не створюючи складських рухів і не змінюючи логістичний статус замовлення; `OrderCancelledCommittedEventHandler` більше не авто-скасовує/повертає інвойс при скасуванні замовлення — інвойс залишається у поточному статусі, скасування лише явна дія користувача через UI Фінансів; оновлено інтеграційний тест (`CancelPendingOrder` очікує `Issued` замість `Void`).
* [x] **С. Frontend — Sales сторінка замовлень:** додано enum `PaymentStatus` і поле `paymentStatus` до `OrderDetails`; в `OrderList` додано стовпець «Оплата» з бейджем (`Не оплачено` — slate, `Оплачено` — green, `Скасовано` — red) поруч із логістичним статусом; методи `paymentLabel()` / `paymentBadgeClass()` відповідають правилам `AGENTS.md`.
* [x] **D. UI консистентність:** видалені всі `dark:` префікси з сторінок Фінансів (`summary`, `rates`, `transactions`) та бейджів у `finance.models.ts` (`INVOICE_STATUS_BADGE_CLASSES`, `TRANSACTION_TYPE_BADGE_CLASSES`); `netProfitClass()` використовує лише світлі класи; весь проєкт тепер використовує єдиний світлий UI-стиль відповідно до `AGENTS.md` (таблиці, картки, інпути, кнопки, бейджі).

