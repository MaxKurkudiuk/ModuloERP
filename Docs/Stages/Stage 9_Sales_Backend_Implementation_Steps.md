# 💰 Деталізований план: Розробка Модуля Продажів (Sales) — Backend

**Ціль етапу:** Створити ізольовану логіку для обробки замовлень у проєкті `ERP.Modules.Sales`. Налаштувати роботу з динамічними даними клієнтів за допомогою JSONB у PostgreSQL, прописати міграції для схеми `sales` та реалізувати REST API для оформлення продажів.

---

### 1. Створення C# моделей (Entities) модуля Продажів
* [x] У проєкті `ERP.Modules.Sales` створити папку `Entities/`.
* [x] Створити клас `Order.cs` (Заголовки замовлень):
  ```csharp
  public class Order
  {
      public int Id { get; set; }
      public int UserId { get; set; } // Хто з менеджерів оформив замовлення
      public string CustomerInfo { get; set; } = "{}"; // Рядок, який мапиться в JSONB (ПІБ, телефон, адреса)
      public OrderStatus Status { get; set; } = OrderStatus.Pending;
      public decimal TotalAmount { get; set; }
      public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

      // Навігаційна властивість до позицій цього замовлення всередині модуля
      public List<OrderItem> Items { get; set; } = new();
  }
  ```
* [x] Створити перерахування (Enum) `OrderStatus.cs` у папку `Enums/` для статусів замовлення:
  ```csharp
  public enum OrderStatus
  {
      Pending,  // Очікує оплати
      Paid,     // Оплачено
      Shipped,  // Відвантажено/Доставлено
      Cancelled // Скасовано
  }
  ```
* [x] Створити клас `OrderItem.cs` (Позиції всередині замовлення):
  ```csharp
  public class OrderItem
  {
      public int Id { get; set; }
      public int OrderId { get; set; }
      public int ItemId { get; set; } // Логічне посилання на core_items.Id
      public int Quantity { get; set; }
      public decimal PriceAtSale { get; set; } // Історична ціна на момент продажу

      public Order? Order { get; set; }
  }
  ```

### 2. Створення DTO (Data Transfer Objects) для Продажів
* [x] Створити папку `DTOs/` для структурування запитів та відповідей:
  * `CreateOrderDto.cs` — містить `CustomerInfo` (як об'єкт або словник) та масив позицій `List<CreateOrderItemDto>`.
  * `CreateOrderItemDto.cs` — містить `ItemId` та `Quantity`.
  * `OrderDetailsDto.cs` — розгорнута модель замовлення, яка повертає `Id`, `CustomerInfo`, `Status`, `TotalAmount`, `CreatedAt` та масив розшифрованих позицій з назвами товарів із Ядра.

### 3. Генерація та застосування міграцій для схеми `sales`
* [x] На основі конфігурації у `SalesDbContext` (яку ми заклали на етапі 5 детального дизайну), згенерувати окрему міграцію для продажів:
  ```bash
  dotnet ef migrations add InitialSales --context SalesDbContext --project ERP.Modules.Sales --startup-project ERP.API --output-dir Data/Migrations
  ```
* [x] Застосувати міграцію до бази даних PostgreSQL у Docker:
  ```bash
  dotnet ef database update --context SalesDbContext --project ERP.Modules.Sales --startup-project ERP.API
  ```
* [x] Перевірити через pgAdmin, що з'явилася схема `sales` з таблицями `"Orders"` та `"OrderItems"` (PascalCase, як в інших модулях — у запитах брати в подвійні лапки), а тип колонки `"CustomerInfo"` визначено як `jsonb`.

### 4. Реалізація Сервісу Продажів та Розрахунку Ціни (Business Logic)
* [x] Створити папку `Services/` та описати інтерфейс `ISalesService.cs` та клас `SalesService.cs`.
* [x] Реалізувати метод `CreateOrderAsync(CreateOrderDto dto, int userId)` всередині ACID-транзакції:
  * Ініціалізувати об'єкт `Order` зі статусом `Pending`.
  * Пройтися циклом по кожній позиції з `dto.Items`, зчитати актуальну ціну товару з `CoreDbContext` (`core_items`) та зафіксувати її в `PriceAtSale`.
  * Розрахувати загальну суму замовлення (`TotalAmount`) як суму продуктів `Quantity * PriceAtSale`.
  * Зберегти зміни в `SalesDbContext`.

### 5. Створення OrdersController
* [x] У проєкті `ERP.Modules.Sales` (або в `ERP.API` у папці `Controllers/`) створити `OrdersController.cs`.
* [x] Захистити його атрибутом `[Authorize]`.
* [x] Реалізувати ендпоінти:
  * `POST api/orders` — приймає `CreateOrderDto`, витягує ID поточного користувача з JWT Claims (`User.FindFirst(ClaimTypes.NameIdentifier)`) та викликає метод сервісу для створення замовлення.
  * `GET api/orders` — повертає список усіх замовлень для менеджерів.
  * `GET api/orders/{id}` — повертає детальну інформацію про конкретний чек.

### 6. Впровадження FluentValidation для замовлень
* [x] Написати валідатор `CreateOrderValidator.cs`, який перевірятиме:
  * Масив позицій товарів не повинен бути порожнім.
  * Кількість для кожної позиції товару має бути строго більшою за нуль (`> 0`).
  * Поле `CustomerInfo` повинно містити обов'язкові атрибути (наприклад, телефон клієнта для зв'язку).

### 7. Тестування API Продажів через Swagger
* [x] Запустити `ERP.API`.
* [x] Авторизуватися в системі, щоб отримати JWT-токен менеджера.
* [x] Надіслати `POST api/orders` з тілом запиту, що містить довільний JSON у `customerInfo` та кілька ID товарів, які існують у схемі `core`.
* [x] Перевірити, що замовлення успішно збереглося у схемі `sales`, а історична ціна зафіксувалася правильно, навіть якщо ціна товару в каталозі зміниться пізніше.
