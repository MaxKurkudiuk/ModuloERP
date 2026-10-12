# 🔄 Деталізований план: Впровадження міжмодульної взаємодії (Event-Driven за допомогою MediatR)

**Ціль етапу:** Налаштувати слабкий зв'язок (Loose Coupling) між модулями. Коли модуль `Sales` створює замовлення, він не повинен викликати сервіси модуля `Inventory` напряму. Замість цього він опублікує подію в шину **MediatR**, а модуль `Inventory` перехопить її й самостійно спише товар зі складу. Якщо списання неможливе (немає товару) — вся транзакція скасується.

---

### 1. Встановлення пакету MediatR на бекенді
* [x] У проєкт `ERP.Core` встановити основний пакет MediatR:
  ```bash
  dotnet add ERP.Core/ERP.Core.csproj package MediatR
  ```
* [x] У головний веб-проєкт `ERP.API` встановити пакет для інтеграції з Dependency Injection (в .NET 8/9 він входить до базового пакету або реєструється напряму через `AddMediatR`):
  ```bash
  dotnet add ERP.API/ERP.API.csproj package MediatR
  ```

### 2. Реєстрація MediatR у `Program.cs`
* [x] У файлі `Program.cs` проєкту `ERP.API` зареєструвати MediatR та вказати йому сканувати збірки (Assemblies) всіх наших модулів для пошуку обробників подій:
  ```csharp
  builder.Services.AddMediatR(cfg => {
      cfg.RegisterServicesFromAssemblies(
          typeof(Program).Assembly,
          typeof(ERP.Core.AssemblyMarker).Assembly,
          typeof(ERP.Modules.Inventory.AssemblyMarker).Assembly,
          typeof(ERP.Modules.Sales.AssemblyMarker).Assembly
      );
  });
  ```
  *(Примітка: Створіть порожній клас `AssemblyMarker.cs` у корені кожного проєкту, щоб зручно посилатися на його тип).*

### 3. Створення спільної події (Event / Notification) в `ERP.Core`
* [x] У проєкті `ERP.Core` створити папку `Events/`.
* [x] Створити клас події `OrderCreatedEvent.cs`, який реалізує інтерфейс `INotification` від MediatR. Цей клас має містити лише необхідні дані для інших модулів:
  ```csharp
  using MediatR;

  public class OrderCreatedEvent : INotification
  {
      public int OrderId { get; set; }
      public int WarehouseId { get; set; } // З якого складу клієнт купує товар
      public List<OrderStockItem> Items { get; set; } = new();
  }

  public class OrderStockItem
  {
      public int ItemId { get; set; }
      public int Quantity { get; set; }
  }
  ```

### 4. Публікація події з Модуля Продажів (`Sales`)
* [x] Впровадити інтерфейс `IMediator` через конструктор у ваш `SalesService.cs`.
* [x] У методі `CreateOrderAsync`, **всередині транзакції** відразу після збереження замовлення в `SalesDbContext` (`await _context.SaveChangesAsync()`), додати код публікації події:
  ```csharp
  var orderEvent = new OrderCreatedEvent
  {
      OrderId = newOrder.Id,
      WarehouseId = dto.WarehouseId,
      Items = newOrder.Items.Select(i => new OrderStockItem { ItemId = i.ItemId, Quantity = i.Quantity }).ToList()
  };

  // Публікуємо подію в систему. Контроль переходить до MediatR
  await _mediator.Publish(orderEvent);
  ```

### 5. Створення Обробника Події (Handler) у Модулі Складу (`Inventory`)
* [x] У проєкті `ERP.Modules.Inventory` створити папку `EventHandlers/`.
* [x] Створити клас `OrderCreatedEventHandler.cs`, який реалізує інтерфейс `INotificationHandler<OrderCreatedEvent>`:
  ```csharp
  using MediatR;

  public class OrderCreatedEventHandler : INotificationHandler<OrderCreatedEvent>
  {
      private readonly InventoryDbContext _inventoryContext;

      public OrderCreatedEventHandler(InventoryDbContext inventoryContext)
      {
          _inventoryContext = inventoryContext;
      }

      public async Task Handle(OrderCreatedEvent notification, CancellationToken cancellationToken)
      {
          foreach (var item in notification.Items)
          {
              // 1. Шукаємо товар на конкретному складі
              var stock = await _inventoryContext.Stocks
                  .FirstOrDefaultAsync(s => s.WarehouseId == notification.WarehouseId && s.ItemId == item.ItemId);

              // 2. Перевіряємо наявність
              if (stock == null || stock.Quantity < item.Quantity)
              {
                  // Кидаємо кастомний ексепшн. Це змусить транзакцію в модулі Sales зробити Rollback!
                  throw new InvalidOperationException($"Недостатньо товару з ID {item.ItemId} на складі.");
              }

              // 3. Зменшуємо залишок
              stock.Quantity -= item.Quantity;
          }

          await _inventoryContext.SaveChangesAsync(cancellationToken);
      }
  }
  ```

### 6. Налаштування наскрізної транзакції (Ефект атомарності)
* [x] Оскільки обидва `DbContext` (`SalesDbContext` та `InventoryDbContext`) працюють з однією фізичною базою даних у межах одного HTTP-запиту, оберніть створення замовлення у `SalesService` у блок транзакції (вже реалізовано в `CreateOrderAsync` з етапу 9.4: `BeginTransactionAsync` → `SaveChangesAsync` → `Publish` → `CommitAsync`, у `catch` — `RollbackAsync` + `throw`; перевірено рев'ю коду 10.6):
  ```csharp
  using var transaction = await _salesContext.Database.BeginTransactionAsync();
  try
  {
      // ... збереження замовлення ...
      // ... await _mediator.Publish(orderEvent); ...
      
      await transaction.CommitAsync(); // Якщо все ок, зокрема і списання складу
  }
  catch
  {
      await transaction.RollbackAsync(); // Якщо Хендлер складу кинув помилку — замовлення теж видалиться!
      throw;
  }
  ```

### 7. Тестування міжмодульної взаємодії
* [x] Запустити `ERP.API`.
* [x] Перевірити поточну кількість залишків певного товару через `GET api/stocks/{warehouseId}` (наприклад, є 10 штук).
* [x] Спробувати створити замовлення через `POST api/orders` на 3 штуки цього товару. Переконатися, що замовлення успішно створено, а залишок на складі автоматично став 7 штук.
* [x] Спробувати створити замовлення на 100 штук того самого товару. Переконатися, що API повернув помилку, замовлення **НЕ** з'явилося в таблиці продажів, а залишок складу залишився рівним 7 (транзакція успішно відкаталася).
