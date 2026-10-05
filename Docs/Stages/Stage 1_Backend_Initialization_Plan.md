# 🧱 Деталізований план: Ініціалізація та налаштування архітектури (Backend)

**Ціль етапу:** Створити каркас Модульного Моноліту на .NET 8/9, підняти базу даних PostgreSQL у Docker та налаштувати ізоляцію таблиць через схеми за допомогою Entity Framework Core.

---

### 1. Створення архітурного каркаса (Solution & Projects)
* [x] Створити кореневу папку проєкту (наприклад, `ModuloERP`) та ініціалізувати порожній .NET Solution:
  ```bash
  dotnet new sln -n ModuloERP
  ```
* [x] Створити головний веб-проєкт Web API (точка входу та хост для модулів):
  ```bash
  dotnet new webapi -n ERP.API
  ```
* [x] Створити бібліотеку класів (Class Library) для загального ядра системи:
  ```bash
  dotnet new classlib -n ERP.Core
  ```
* [x] Створити бібліотеки класів для ізольованих бізнес-модулів:
  ```bash
  dotnet new classlib -n ERP.Modules.Inventory
  dotnet new classlib -n ERP.Modules.Sales
  ```
* [x] Додати всі створені проєкти до загального файлу Solution (`.sln`):
  ```bash
  dotnet sln add ERP.API/ERP.API.csproj ERP.Core/ERP.Core.csproj ERP.Modules.Inventory/ERP.Modules.Inventory.csproj ERP.Modules.Sales/ERP.Modules.Sales.csproj
  ```
* [x] Налаштувати посилання між проєктами (References):
  * `ERP.Modules.Inventory` та `ERP.Modules.Sales` повинні посилатися на `ERP.Core`.
  * `ERP.API` повинен посилатися на всі три проєкти (`Core`, `Inventory`, `Sales`), щоб реєструвати їхні сервіси.

### 2. Встановлення NuGet-пакетів для роботи з БД
* [x] У проєкт `ERP.Core` встановити базові пакети Entity Framework Core:
  ```bash
  dotnet add ERP.Core/ERP.Core.csproj package Microsoft.EntityFrameworkCore
  ```
* [x] У проєкти `ERP.API`, `ERP.Modules.Inventory` та `ERP.Modules.Sales` встановити провайдер PostgreSQL та інструменти міграцій:
  ```bash
  dotnet add <Шлях_До_Проєкту> package Npgsql.EntityFrameworkCore.PostgreSQL
  dotnet add <Шлях_До_Проєкту> package Microsoft.EntityFrameworkCore.Design
  ```

### 3. Конфігурація Docker для PostgreSQL
* [x] Створити у корені Solution файл `docker-compose.yml`:
  ```yaml
  services:
    erp_db:
      image: postgres:17-alpine
      container_name: erp_postgres_db
      environment:
        POSTGRES_USER: erp_admin
        POSTGRES_PASSWORD: erp_secure_password123
        POSTGRES_DB: modulo_erp_db
      ports:
        - "5432:5432"
      volumes:
        - pgdata:/var/lib/postgresql/data

  volumes:
    pgdata:
  ```
* [x] Запустити базу даних у фоновому режимі через термінал:
  ```bash
  docker compose up -d
  ```

### 4. Налаштування Connection String
* [x] У проєкті `ERP.API` відкрити файл `appsettings.json` та додати секцію підключення до Docker-контейнера БД:
  ```json
  "ConnectionStrings": {
    "DefaultConnection": "Host=localhost;Port=5432;Database=modulo_erp_db;Username=erp_admin;Password=erp_secure_password123"
  }
  ```

### 5. Проектування модульних контекстів БД (DbContext)
* [x] В `ERP.Core` створити `CoreDbContext` для загальних таблиць (користувачі, аутентифікація).
* [x] В `ERP.Modules.Inventory` створити `InventoryDbContext` для сутностей складу (склади, залишки).
* [x] В `ERP.Modules.Sales` створити `SalesDbContext` для сутностей замовлень (чеки, позиції замовлень).

### 6. Розділення бази даних на фізичні схеми (PostgreSQL Schemas)
* [x] Перевизначити метод `OnModelCreating` у кожному контексті, щоб розділити таблиці за схемами в PostgreSQL:
  * Для `CoreDbContext`:
    ```csharp
    modelBuilder.HasDefaultSchema("core");
    ```
  * Для `InventoryDbContext`:
    ```csharp
    modelBuilder.HasDefaultSchema("inventory");
    ```
  * Для `SalesDbContext`:
    ```csharp
    modelBuilder.HasDefaultSchema("sales");
    ```

### 7. Реєстрація сервісів та DbContext у Dependency Injection
* [ ] У файлі `Program.cs` проєкту `ERP.API` зчитати рядок підключення та зареєструвати всі контексти баз даних:
  ```csharp
  var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");

  builder.Services.AddDbContext<CoreDbContext>(options => options.UseNpgsql(connectionString));
  builder.Services.AddDbContext<InventoryDbContext>(options => options.UseNpgsql(connectionString));
  builder.Services.AddDbContext<SalesDbContext>(options => options.UseNpgsql(connectionString));
  ```
* [ ] Запустити проєкт `ERP.API` через `dotnet run` або Visual Studio / Rider та переконатися, що сторінка Swagger відкривається без помилок.
