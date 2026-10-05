# 📂 Деталізований план: Проектування Ядра бази даних (Core DB)

**Ціль етапу:** Створити С# моделі (сутності) для Ядра системи, описати гнучкі типи даних, налаштувати зв'язки та успішно згенерувати й застосувати першу міграцію для схеми `core` у PostgreSQL.

---

### 1. Створення С# класів моделей (Entities) у проєкті `ERP.Core`
* [x] В `ERP.Core` створити папку `Entities/`.
* [x] Створити клас `User.cs` для користувачів системи:
  ```csharp
  public class User
  {
      public int Id { get; set; }
      public string Username { get; set; } = string.Empty;
      public string Email { get; set; } = string.Empty;
      public string PasswordHash { get; set; } = string.Empty;
      public UserRole Role { get; set; }
      public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
  }
  ```
* [x] Створити перерахування (Enum) `UserRole.cs` у папку `Enums/` для ролей:
  ```csharp
  public enum UserRole
  {
      Admin,
      Manager,
      WarehouseWorker
  }
  ```
* [x] Створити клас `CoreItem.cs` для універсального каталогу (товарів/послуг):
  ```csharp
  public class CoreItem
  {
      public int Id { get; set; }
      public string Code { get; set; } = string.Empty; // SKU або штрих-код
      public string Name { get; set; } = string.Empty;
      public string Type { get; set; } = "Product"; // 'Product', 'Service', 'Asset'
      public decimal BasePrice { get; set; }
      public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
  }
  ```

### 2. Конфігурація Fluent API в `CoreDbContext`
* [x] Відкрити створений раніше `CoreDbContext.cs`.
* [x] У методі `OnModelCreating` детально прописати правила для сутності `User`:
  * Встановити обмеження за довжиною (`HasMaxLength`) для полів `Username` та `Email`.
  * Створити унікальний індекс для `Email`.
  * Налаштувати конвертацію `UserRole` в рядок за допомогою `.HasConversion<string>()`.
* [x] Прописати правила для сутності `CoreItem`:
  * Встановити унікальний індекс на `Code` (SKU).
  * Налаштувати точність для збереження грошей (`HasPrecision(10, 2)`), щоб уникнути проблем із округленням у PostgreSQL.

### 3. Підготовка до генерації міграцій
* [ ] Переконатися, що у вашій операційній системі встановлено глобальний інструмент Entity Framework CLI. Якщо ні, виконати в терміналі:
  ```bash
  dotnet tool install --global dotnet-ef
  ```
* [ ] Перевірити правильність посилань (References): головний веб-проєкт `ERP.API` повинен бачити проєкт `ERP.Core`.

### 4. Генерація першої міграції для Ядра (Core)
* [ ] Запустити Docker-контейнер з PostgreSQL (`docker compose up -d`), якщо він був вимкнений.
* [ ] Відкрити термінал у кореневій папці вашого Solution та виконати команду генерації міграції, чітко вказавши контекст та цільові проєкти:
  ```bash
  dotnet ef migrations add InitialCore --context CoreDbContext --project ERP.Core --startup-project ERP.API --output-dir Data/Migrations
  ```
* [ ] Перевірити створену папку `Data/Migrations` у проєкті `ERP.Core` — там мають з'явитися файли коду міграції, де прописано створення схеми `core` та таблиць `core.Users` і `core.Items`.

### 5. Застосування міграції до PostgreSQL
* [ ] Виконати команду оновлення бази даних у терміналі:
  ```bash
  dotnet ef database update --context CoreDbContext --project ERP.Core --startup-project ERP.API
  ```

### 6. Верифікація структури БД
* [ ] Підключитися до бази даних за допомогою **pgAdmin**, **DBeaver** або вбудованих інструментів вашої IDE (Rider/Visual Studio).
* [ ] Переконатися, що всередині бази даних `modulo_erp_db` з'явилася фізична схема з назвою `core`.
* [ ] Перевірити наявність таблиць `users` та `items` всередині цієї схеми, а також системної таблиці `__EFMigrationsHistory` для контролю версій міграцій ядра.
