# 🔐 Деталізований план: Реалізація системи автентифікації та безпеки (Auth)

**Ціль етапу:** Реалізувати безпечну автентифікацію користувачів за допомогою **JWT-токенів**, захистити паролі за допомогою хешування (BCrypt) та впровадити обмеження доступу (RBAC) до API залежно від ролі працівника.

---

### 1. Встановлення пакетів для безпеки та JWT
* [x] У проєкт `ERP.Core` встановити пакет для хешування паролів:
  ```bash
  dotnet add ERP.Core/ERP.Core.csproj package BCrypt.Net-Next
  ```
* [x] У головний проєкт `ERP.API` встановити пакети для підтримки JWT Bearer автентифікації:
  ```bash
  dotnet add ERP.API/ERP.API.csproj package Microsoft.AspNetCore.Authentication.JwtBearer
  ```

### 2. Конфігурація налаштувань JWT в `appsettings.json`
* [x] Відкрити файл `appsettings.json` у проєкті `ERP.API` та додати секцію з налаштуваннями токена (ключ повинен бути довгим і секретним):
  ```json
  "JwtSettings": {
    "Secret": "A_Very_Long_And_Super_Secret_Key_For_Modulo_ERP_2026!",
    "Issuer": "ModuloERP.API",
    "Audience": "ModuloERP.Angular",
    "ExpiryInMinutes": 60
  }
  ```

### 3. Створення сервісу токенів (Token Service)
* [x] В `ERP.Core` створити інтерфейс `IJwtTokenService.cs` та його реалізацію `JwtTokenService.cs`.
* [x] Написати метод `GenerateToken(User user)`, який:
  * Зчитує налаштування `JwtSettings`.
  * Формує список **Claims** (ідентифікатор користувача, його Email та роль: `ClaimTypes.Role`).
  * Створює та підписує токен за допомогою алгоритму `HmacSha256`.
  ```csharp
  public string GenerateToken(User user)
    {
        var secret = _configuration["JwtSettings:Secret"];
        if (string.IsNullOrWhiteSpace(secret))
        {
            throw new InvalidOperationException(
                "JWT secret is not configured. Set 'JwtSettings:Secret' via User Secrets.");
        }

        var issuer = _configuration["JwtSettings:Issuer"];
        var audience = _configuration["JwtSettings:Audience"];
        var expiryMinutes = _configuration.GetValue<int>("JwtSettings:ExpiryInMinutes", 60);

        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new Claim(JwtRegisteredClaimNames.Email, user.Email),
            new Claim(ClaimTypes.Name, user.Username),
            new Claim(ClaimTypes.Role, user.Role.ToString())
        };

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var token = new JwtSecurityToken(
            issuer: issuer,
            audience: audience,
            claims: claims,
            expires: DateTime.UtcNow.AddMinutes(expiryMinutes),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
  ```
  * Реєстрація сервісу у Program.cs
  ```csharp
  builder.Services.AddScoped<IJwtTokenService, JwtTokenService>();
  ```

### 4. Налаштування Middleware автентифікації в `Program.cs`
* [x] У файлі `Program.cs` проєкту `ERP.API` зареєструвати сервіси автентифікації та авторизації:
  ```csharp
  using Microsoft.AspNetCore.Authentication.JwtBearer;
  using Microsoft.IdentityModel.Tokens;
  using System.Text;

  var jwtSecret = builder.Configuration["JwtSettings:Secret"];
  if (string.IsNullOrWhiteSpace(jwtSecret))
  {
      throw new InvalidOperationException(
          "JWT secret is not configured. Set 'JwtSettings:Secret' via User Secrets.");
  }
  builder.Services.AddAuthentication(options =>
  {
      options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
      options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
  })
  .AddJwtBearer(options =>
  {
      options.TokenValidationParameters = new TokenValidationParameters
      {
          ValidateIssuer = true,
          ValidateAudience = true,
          ValidateLifetime = true,
          ValidateIssuerSigningKey = true,
          ValidIssuer = builder.Configuration["JwtSettings:Issuer"],
          ValidAudience = builder.Configuration["JwtSettings:Audience"],
          IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(builder.Configuration[jwtSecret]))
      };
  });

  builder.Services.AddAuthorization();
  ```
* [x] У тому ж файлі `Program.cs` обов'язково викликати конвеєри обробки запитів (після `UseRouting()`, але перед `MapControllers()`):
  ```csharp
  app.UseAuthentication(); // Хто ти? (перевірка токена)
  app.UseAuthorization();  // Що тобі дозволено? (перевірка ролей)
  ```

### 5. Створення DTO (Data Transfer Objects) для Auth
* [x] В `ERP.Core` створити папку `DTOs/` та описати моделі для запитів та відповідей:
  * `RegisterRequestDto.cs` (Username, Email, Password, Role).
  * `LoginRequestDto.cs` (Email, Password).
  * `AuthResponseDto.cs` (Token, Username, Role).

### 6. Створення AuthController та логіки входу/реєстрації
* [ ] У проєкті `ERP.API` створити новий контролер `AuthController.cs`.
* [ ] Реалізувати ендпоінт `POST api/auth/register`:
  * Перевірити, чи Email вже не зайнятий.
  * Захешувати пароль за допомогою `BCrypt.Net.BCrypt.HashPassword(request.Password)`.
  * Зберегти користувача в `CoreDbContext`.
* [ ] Реалізувати ендпоінт `POST api/auth/login`:
  * Знайти користувача за Email у базі.
  * Перевірити пароль за допомогою `BCrypt.Net.BCrypt.Verify(request.Password, user.PasswordHash)`.
  * Якщо пароль вірний — згенерувати токен через `IJwtTokenService` і повернути `AuthResponseDto`.

### 7. Тестування та захист ендпоінтів (RBAC Verification)
* [ ] Для тестування додати атрибути захисту на будь-який тестовий контролер:
  * `[Authorize]` — доступ лише для залогінених користувачів з токеном.
  * `[Authorize(Roles = "Admin")]` — доступ виключно для Адміністраторів системи.
* [ ] Запустити проєкт та перевірити роботу через Swagger або Postman:
  1. Надіслати запит на логін -> скопіювати отриманий токен.
  2. Вставити токен у поле Authorization (Bearer token) у Swagger.
  3. Спробувати зайти на захищений ендпоінт під різними ролями (Admin / WarehouseWorker) для перевірки обмежень.
