# 📦 Деталізований план: Розробка Модуля Складу (Inventory) — Backend

**Ціль етапу:** Створити ізольовану бізнес-логіку для складського обліку всередині проєкту `ERP.Modules.Inventory`, описати сутності, налаштувати міграції для схеми `inventory` та реалізувати REST API для управління залишками.

---

### 1. Створення C# моделей (Entities) модуля Складу
* [x] У проєкті `ERP.Modules.Inventory` створити папку `Entities/`.
* [x] Створити клас `Warehouse.cs` (Склади):
  ```csharp
  public class Warehouse
  {
      public int Id { get; set; }
      public string Name { get; set; } = string.Empty;
      public string Location { get; set; } = string.Empty;
      public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
  }
  ```
* [x] Створити клас `Stock.cs` (Фактичні залишки товарів на складах):
  ```csharp
  public class Stock
  {
      public int Id { get; set; }
      public int WarehouseId { get; set; }
      public int ItemId { get; set; } // Логічне посилання на core_items.Id
      public int Quantity { get; set; }
      public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

      // Навігаційна властивість лише всередині свого модуля
      public Warehouse? Warehouse { get; set; }
  }
  ```

### 2. Валідація даних модуля за допомогою FluentValidation
* [x] Встановити пакет валідації у проєкт модуля:
  ```bash
  dotnet add ERP.Modules.Inventory/ERP.Modules.Inventory.csproj package FluentValidation.DependencyInjectionExtensions
  ```
* [x] Створити папку `Validators/` та написати `CreateWarehouseValidator.cs`, який перевірятиме, щоб назва складу не була порожньою та мала довжину від 3 до 100 символів.
* [x] Створити `UpdateStockValidator.cs`, який гарантуватиме, що кількість товару (`Quantity`) під час оновлення не є від'ємною (`>= 0`).

### 3. Створення DTO (Data Transfer Objects) для Складу
* [x] Створити папку `DTOs/` для обміну даними з фронтендом:
  * `WarehouseDto.cs` (Id, Name, Location) — для виведення списку складів.
  * `StockDto.cs` (Id, WarehouseName, ItemId, ItemName, ItemCode, Quantity) — плоска модель для виведення залишків у таблицю Angular.
  * `AdjustStockDto.cs` (WarehouseId, ItemId, Quantity) — для запиту на додавання або списання товару.

### 4. Генерація та застосування міграцій для схеми `inventory`
* [x] На основі конфігурації у `InventoryDbContext` (яку ми заклали на етапі 5 детального дизайну), згенерувати окрему міграцію для складу:
  ```bash
  dotnet ef migrations add InitialInventory --context InventoryDbContext --project ERP.Modules.Inventory --startup-project ERP.API --output-dir Data/Migrations
  ```
* [x] Застосувати міграцію до бази даних PostgreSQL у Docker:
  ```bash
  dotnet ef database update --context InventoryDbContext --project ERP.Modules.Inventory --startup-project ERP.API
  ```
* [x] Перевірити через pgAdmin/DBeaver, що в базі з'явилася фізична схема `inventory` з таблицями `warehouses` та `stocks`.

### 5. Реалізація Складського Сервісу (Business Logic)
* [x] Створити папку `Services/` та описати інтерфейс `IInventoryService.cs` та клас `InventoryService.cs`.
* [x] Реалізувати методи:
  * `GetStocksByWarehouseAsync(int warehouseId)` — завантажує залишки. Оскільки нам потрібні назви товарів, сервіс може робити логічний `JOIN` через LINQ, використовуючи `InventoryDbContext` та `CoreDbContext` (тільки для читання назви товару за `ItemId`). [x]
  * `AdjustStockAsync(AdjustStockDto dto)` — знаходить запис у таблиці `stocks`. Якщо товару на складі ще немає — створює рядок, якщо є — додає/віднімає кількість та зберігає зміни. [x]

### 6. Створення WarehousesController та StocksController
* [ ] У проєкті `ERP.Modules.Inventory` (або напряму в `ERP.API` у папці `Controllers/`) створити два контролери.
* [ ] `WarehousesController.cs` — реалізувати `GET api/warehouses` (список) та `POST api/warehouses` (створення нового складу). Захистити за допомогою атрибута `[Authorize(Roles = "Admin,Manager")]`.
* [ ] `StocksController.cs` — реалізувати `GET api/stocks/{warehouseId}` (перегляд залишків) та `POST api/stocks/adjust` (прийом/списання товару). Дозволити доступ для ролі `WarehouseWorker`.

### 7. Тестування API Складу через Swagger
* [ ] Запустити проєкт `ERP.API`.
* [ ] За допомогою Swagger спочатку створити тестовий товар у модулі Core, щоб отримати його `ItemId`.
* [ ] Створити склад через `POST api/warehouses`.
* [ ] Викликати `POST api/stocks/adjust`, щоб "покласти" 50 одиниць створеного товару на новий склад.
* [ ] Викликати `GET api/stocks/{warehouseId}` та переконатися, що база даних повернула правильну кількість залишків.
