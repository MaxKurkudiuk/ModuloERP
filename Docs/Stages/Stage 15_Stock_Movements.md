# 📋 План реалізації Журналу складських операцій (Stock Movements Log)

Цей документ описує створення системи аудиту та логування всіх складських операцій (оприбуткування, списання, переміщення) для забезпечення 100% прозорості залишків.

---

## 🏗 Крок 1. Бекенд: Модель даних та міграція
* [x] **Створити сутність `StockMovement`:** (`ERP.Modules.Inventory/Entities/StockMovement.cs`, `StockMovementType.cs`, `Data/Configurations/StockMovementConfiguration.cs`, `DbSet` в `InventoryDbContext`)
  * `Id` (int) — первинний ключ (як у `Stock`/`Warehouse`).
  * `SourceWarehouseId` (int) — склад операції (для оприбуткування/списання — той, на якому провели; для переміщення — звідки).
  * `TargetWarehouseId` (int, Nullable) — тільки для `Transfer`.
  * `ItemId` (int) — логічне посилання на `core_items.Id` (без cross-context FK — той самий прийом, що в `Stock`; назви товарів дістаються окремим запитом до Core, як у `GetStocksByWarehouseAsync`).
  * `Type` (Enum) — `Inbound` (Оприбуткування), `Outbound` (Списання), `Transfer` (Переміщення).
  * `Quantity` (int) — кількість зміненого товару (додатне; перевірка — на кроці 15.2 у сервісі).
  * `CreatedBy` (string, max 256) — ім'я користувача, який здійснив операцію.
  * `CreatedAt` (DateTime, UTC) — дата та точний час операції.
  * Аудит-правило: зв'язки на склади — `DeleteBehavior.Restrict` (журнал переживає видалення складу, на відміну від `Stock` з cascade).
  * Індекси під фільтри кроку 15.3: `SourceWarehouseId`, `TargetWarehouseId`, `CreatedAt`, `Type`.
* [x] **Згенерувати та застосувати міграцію бази даних.** (`AddStockMovements`: тільки `CreateTable`, без втрат даних; накладено на dev-БД; `dotnet test` 31/31.)

---

## 🔄 Крок 2. Бекенд: Інтеграція в бізнес-логіку операцій
* [x] **Впровадити логування в існуючі сервіси:** (`InventoryService`, `StocksController`, `IInventoryService`)
  * `AdjustStockAsync`: запис `Inbound` (знак ≥ 0) / `Outbound` (від'ємний), `Quantity = |delta|`, в тому ж `SaveChanges` — сток і журнал компустяться атомарно.
  * `TransferStockAsync`: один рядок `Transfer` із заповненими `SourceWarehouseId` + `TargetWarehouseId` всередині існуючої явної транзакції — rollback стирає журнал разом з ногами.
  * `CreatedBy` йде окремим параметром з контролера (`User.Identity?.Name`, JWT кладе username в `ClaimTypes.Name`; fallback `"system"` + trim у сервісі) — не з DTO, щоб його не можна було підробити.
* [x] **Розширити покриття тестами:** `StockTransferTests.TransferStock_CreatesSingleTransferMovementLog` + новий `StockMovementTests` (Inbound/Outbound через HTTP). Усі три перевіряють атрибуцію `CreatedBy == "test-manager"`. `dotnet test` 34/34.
* [x] **Журналювання замовлень (доповнення 15.2):** `OrderCreatedEventHandler` пише по одному `Outbound`-рядку на позицію, `OrderCancelledEventHandler` — по одному `Inbound`-рядку (компенсація), обидва в тому ж `SaveChanges`. Події не несуть username, тому `CreatedBy = "Замовлення #id"` — ручні операції видно за іменем користувача, системні — за номером замовлення. Перевірено розширенням `SuccessfulSaleTests` (Outbound + атрибуція) і `CancelPendingOrder` (Inbound повернення + Outbound продажу).

---

## 📡 Крок 3. Бекенд: API Ендпоінти
* [x] **Реалізувати `GET /api/stocks/movements`:** (`StockMovementDto`, `StockMovementQuery`, `PagedResult<T>`, `IInventoryService.GetMovementsAsync`, `StocksController.GetMovements`)
  * Загальний список рухів з підтримкою пагінації (`page`, `pageSize`; дефолти 1/20, `pageSize` клампиться 1…100; відповідь `{ items, totalCount, page, pageSize }`).
  * Фільтрація за `WarehouseId` — збігається з будь-якою ногою (переміщення належить історії обох складів).
  * Фільтрація за датами (`fromDate`, `toDate` по `CreatedAt`) та типом операції (`type`: 0/1/2 або ім'ям enum).
  * Сортування — нові зверху (`CreatedAt` desc, тайбрейк `Id` desc).
  * `Include/Join` для назв: склади — зі свого контексту, товари (`ItemCode`, `ItemName`) — read-join до Core тим самим прийомом, що `GetStocksByWarehouseAsync`; відсутні — `"—"`.
  * Enum серіалізується числом (дефолтний `AddControllers()`, як і `OrderStatus`) — фронт 15.4 мапитиме числа.
  * Auth — ті ж ролі контролера (`Admin,Manager,WarehouseWorker`); без токена → 401.
  * Покрито 4 тестами в `StockMovementTests` (порядок + джойни, фільтри склад/тип/дата, пагінація, 401). `dotnet test` 38/38.

---

## 🎨 Крок 4. Фронтенд: Інтерфейс загального Журналу
* [ ] **Створити нову сторінку/вкладку «Історія операцій»:**
  * Додати пункт меню в бокову панель ERP.
  * Реалізувати головну таблицю з колонками: `Дата/Час` | `Користувач` | `Тип` | `Товар (SKU)` | `Кількість` | `Зі складу` | `На склад`.
* [ ] **Колірне кодування типів операцій (Краща практика UX):**
  * `Оприбуткування` — зелений текст або зелений бейдж (`+10 шт.`).
  * `Списання` — червоний текст або червоний бейдж (`-2 шт.`).
  * `Переміщення` — синій текст або іконка стрілочки між складами (`Склад А ➔ Склад Б`).
* [ ] **Блок фільтрів:** Додати зверху над таблицею випадаючі списки для вибору складу, типу операції та календар для вибору періоду дат.
