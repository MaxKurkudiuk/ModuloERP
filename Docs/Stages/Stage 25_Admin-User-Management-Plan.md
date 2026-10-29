# 📋 План: Розширення інтерфейсу адміністратора (Admin UI) (Stage 25)

Цей етап додає сторінку управління користувачами (`/admin/users`), де Адміністратор може активувати профілі з статусом `PendingApproval`, змінювати ролі та блокувати/розблокувати користувачів. Зараз активація відбувається вручну через базу даних; після Stage 25 — повноцінний UI з адмін-контролем.

> Джерело вимог: `Docs/Project upgrade plan_01.txt`, п. 3.2 «Розширення інтерфейсу адміністратора (Admin UI)»:
> * зараз активація користувачів PendingApproval відбувається вручну через базу даних;
> * необхідно створити сторінку «Управління користувачами» (`/admin/users`), де Адміністратор кнопкою може активувати профіль, змінювати ролі або блокувати користувачів.

> **Стан на старт (після Stage 24):** `User` має `Id`, `FirstName`, `LastName`, `Email`, `PasswordHash`, `Role` (`Admin`/`Manager`/`WarehouseWorker`), `Status` (`Active`/`PendingApproval`), `CreatedAt`, `DisplayName`. `AuthController.Register` створює акаунт як `PendingApproval` і повертає `202` без токена; `Login` повертає `403`, поки статус не `Active`. Адміністратор актує користувачів вручну через БД (через `TestFixture.ActivateUserAsync` у тестах). Немає `UsersController`, немає статусу `Blocked`, немає фронтенд-сторінки адміністрування користувачів. Усі тексти UI — українською; таблиці консистентні у світлій і темній темах.

---

## 🧭 Ключові рішення етапу

* **Новий статус `Blocked`.** У `UserStatus` додається `Blocked` між `PendingApproval` та `Active` (або після `Active` — порядок не важливий для БД, але логічно: `PendingApproval → Active → Blocked`). Блокований користувач не може увійти (`Login` → `403`), як і `PendingApproval`. Блокування — м'яке (нийкий фізичного видалення).
* **Окремий `UsersController` у `ERP.API`.** Весь адмін-UI керує користувачами через HTTP API; бізнес-логіка лежить у сервісі/контролері, а не в новому модулі, тому користувачі залишаються в `CoreDbContext`. Контролер — `[Authorize(Roles = "Admin")]`.
* **Захист від самоблокування/самозмені ролі.** Користувач не може заблокувати себе ani змінити свою ролі через адмін-API (повертає `400`). Це логіка контролера/сервісу, а не БД.
* **Лениве завантаження фронтенд-фічи `admin`.** Маршрут `/admin/users` завантажується через `loadChildren`, як і інші функціональні блоки. Пункт меню «Користувачі» у сайдбарі відображається лише для `Admin`.
* **Темна тема та консистентність.** Сторінка використовує `UiTable`, `UiModal`, `UiButton`, `UiInput` і поточну палітру темної теми; порожні стани, скелетони та інлайн-помилки відповідають загальному стилю проєкту.

---

## 🏗 Крок 1. Бекенд: модель користувача та статус `Blocked`

* [ ] У `ERP.Core/Enums/UserStatus.cs` додати `Blocked`:
  ```csharp
  public enum UserStatus
  {
      Active,
      PendingApproval,
      Blocked,
  }
  ```
  * Коментар оновити: заблокований користувач не може увійти; активування/блокування робить лише адміністратор.
* [ ] Згенерувати міграцію для `CoreDbContext` (нове значення enum зберігається як рядок/число за поточною конфігурацією; якщо `HasConversion<string>()` — потрібно перевірити конфігурацію користувача; якщо немає — додати).
* [ ] У `AuthController.Login` додати перевірку `Blocked` (вже є перевірка `!= Active`, тому `Blocked` автоматично дає `403`; оновити текст помилки optional: "Акаунт заблокований адміністратором.").
* [ ] Оновити `TestFixture` і інтеграційні тести, якщо вони залежать від точного списку статусів (за потреби, якщо тести створюють користувачів і очікують `PendingApproval`).

---

## 🔌 Крок 2. Бекенд: DTO, валідатори і сервіс управління користувачами

* [ ] Додати DTO у `ERP.Core/DTOs/` (або локально в контролері, як за зразком профілю):
  * `UserListDto`: `Id`, `Email`, `DisplayName`, `Role`, `Status`, `CreatedAt`.
  * `UserDetailsDto`: `Id`, `FirstName`, `LastName`, `Email`, `Role`, `Status`, `CreatedAt`.
  * `UpdateUserStatusDto`: `Status` (`Active` | `Blocked`).
  * `UpdateUserRoleDto`: `Role` (`Admin` | `Manager` | `WarehouseWorker`).
  * `UserQuery`: `Page`, `PageSize`, `Search?` (за email/ім'ям), `Status?`, `Role?`.
  * `PagedResult<UserListDto>` — використати існуючий `PagedResult<T>`, якщо він доступний у `ERP.Core`, або локальний за зразком `ERP.Modules.Inventory.DTOs.PagedResult`.
* [ ] Додати валідатори (FluentValidation):
  * `UpdateUserStatusValidator`: статус обов'язковий, має бути одним із дозволених.
  * `UpdateUserRoleValidator`: роль обов'язкова, має бути однією з відомих.
  * Українські повідомлення помилок.
* [ ] Додати сервіс `IUserAdminService` / `UserAdminService` (у `ERP.Core/Services` або безпосередньо в контролері, якщо проста логіка):
  * `GetUsersAsync(query)` — paged список із фільтрами;
  * `GetUserAsync(id)` — деталі;
  * `ActivateUserAsync(id)` — `PendingApproval → Active`;
  * `BlockUserAsync(id)` — `Active/PendingApproval → Blocked`;
  * `UnblockUserAsync(id)` — `Blocked → Active`;
  * `UpdateUserRoleAsync(id, role)` — зміна ролі;
  * захист: не можна заблокувати/змінити роль себе (перевірка за поточним `UserId` з JWT).
* [ ] Реєстрація сервісу у DI (`CoreExtension` або безпосередньо в `Program.cs`).

---

## 🎮 Крок 3. Бекенд: `UsersController` (Admin API)

* [ ] Створити `ERP.API/Controllers/UsersController.cs`:
  ```csharp
  [ApiController]
  [Route("api/users")]
  [Authorize(Roles = "Admin")]
  public class UsersController(...) : ControllerBase
  ```
* [ ] Ендпоінти:
  * `GET /api/users?page=&pageSize=&search=&status=&role=` → `PagedResult<UserListDto>`;
  * `GET /api/users/{id:int}` → `UserDetailsDto` (404 якщо не знайдено);
  * `PATCH /api/users/{id:int}/activate` → 200 / 400 якщо користувач уже активний або не знайдено;
  * `PATCH /api/users/{id:int}/block` → 200 / 400 якщо неможливо заблокувати себе або не знайдено;
  * `PATCH /api/users/{id:int}/unblock` → 200 / 400 якщо не заблокований;
  * `PATCH /api/users/{id:int}/role` → 200 / 400 якщо неможливо змінити роль себе або не знайдено.
* [ ] Всі відповіді помилок — українською (`ValidationProblem`, `KeyNotFoundException` → 404, `InvalidOperationException` → 400).
* [ ] Додати SWAGGER-опис для ендпоінтів.
* [ ] Перевірити, що `WarehouseWorker`/`Manager`negative не мають доступу (403).

---

## 🎨 Крок 4. Frontend: lazy-loaded `admin` функціональна область

* [ ] Створити `erp-frontend/src/app/features/admin/admin.routes.ts`:
  ```ts
  export const ADMIN_ROUTES: Routes = [
    { path: 'users', title: 'Користувачі', component: UserList },
  ];
  ```
* [ ] Додати маршрут у `app.routes.ts`:
  ```ts
  {
    path: 'admin',
    loadChildren: () => import('./features/admin/admin.routes').then((m) => m.ADMIN_ROUTES),
    canActivate: [authGuard],
    // можна додати canMatch/guard для Admin лише
  }
  ```
* [ ] Створити `UserList` сторінку (`erp-frontend/src/app/features/admin/pages/user-list/user-list.ts` + `.html`):
  * таблиця `UiTable` із стовпцями: Email, Ім'я/Прізвище (DisplayName), Роль, Статус, Дата реєстрації, Дії;
  * фільтри: пошук за email/ім'ям, статус (`Active`/`PendingApproval`/`Blocked`), роль;
  * пагінація за зразком інших списків проєкту;
  * дії у рядку:
    - «Активувати» (для `PendingApproval`);
    - «Заблокувати» / «Розблокувати» (для `Active`/`Blocked`);
    - зміна ролі (drop-down або модалка: `Admin`/`Manager`/`WarehouseWorker`);
  * модалка підтвердження для блокування/зміни ролі (через `UiModal`);
  * toast-повідомлення після успішної дії (українською).
* [ ] Додати пункт «Користувачі» у сайдбар (`AppLayout` або відповідний компонент меню), видимий лише для `Admin`; активний стан при `/admin/users`.
* [ ] Модель користувача у фронтенд (`user.models.ts` або в межах `admin`): `UserListItem`, `UserRole`, `UserStatus` — camelCase, числові enum (без `JsonStringEnumConverter` на бекенді).

---

## 🔐 Крок 5. Доступи та захист (guards)

* [ ] Перевірити, що `authGuard` вже має перевірку ролі або додати `adminGuard` (`canActivate: [adminGuard]`) для маршруту `/admin`.
* [ ] Бекенд: всі ендпоінти `UsersController` — `[Authorize(Roles = "Admin")]`.
* [ ] Фронтенд: пункт меню і маршрут доступні лише якщо роль поточного користувача — `Admin` (з JWT payload).
* [ ] Анонімний доступ → 401; `Manager`/`WarehouseWorker` → 403 на `/api/users/*` і `/admin/users`.

---

## 🧪 План тестів

### Backend
* [ ] `UserAdminTests`:
  * `GET /api/users` повертає сторінку користувачів із правильними полями;
  * фільтри за статусом/роллю/пошуком працюють;
  * пагінація (`page`, `pageSize`) відповідає загальному зразку;
  * `PATCH /api/users/{id}/activate` активує `PendingApproval` користувача;
  * `PATCH /api/users/{id}/block` блокує активного користувача (login після цього → 403);
  * `PATCH /api/users/{id}/unblock` розблокує;
  * `PATCH /api/users/{id}/role` змінює роль;
  * неможливо заблокувати себе / змінити свою роль → 400;
  * невідомий `id` → 404;
  * анонім → 401; `Manager`/`WarehouseWorker` → 403;
  * українські тексти помилок.
* [ ] Оновити `RegistrationTests` / `LoginTests` (якщо потрібно) для нового статусу `Blocked`.
* [ ] Усі тести — в колекції `integration`, дельта-підхід, унікальні email-префікси, без абсолютних COUNT.

### Frontend
* [ ] Спеки на `UserList`: рендер таблиці, фільтри, активування/блокировка/зміна ролі, модалка підтвердження, порожній стан, помилки API.
* [ ] Перевірка, що пункт меню «Користувачі» з'являється лише для `Admin`.
* [ ] Існуючі спеки проходять без змін.
* [ ] `ng test`, `ng build` — чисто; перевірити темну тему.

---

## 📚 Документація та фінальна верифікація

* [ ] Оновити `README.md`: Stages 1–25, сторінка `/admin/users`, ендпоінти `GET /api/users`, `PATCH /api/users/{id}/activate|block|unblock|role`, статус `Blocked`, роль `Admin` для управління користувачами.
* [ ] Оновити `ERP.API.http`: приклади `GET /api/users?page=1&pageSize=20`, `PATCH /api/users/{id}/activate`, `PATCH /api/users/{id}/block`, `PATCH /api/users/{id}/role`.
* [ ] Ручний E2E:
  1. Зареєструвати нового користувача → статус `PendingApproval`, логін → 403;
  2. Увійти як `Admin` → відкрити `/admin/users` → бачить нового користувача у списку;
  3. Натиснути «Активувати» → статус стане `Active`, користувач може увійти;
  4. Змінити роль на `Manager` → роль оновилася;
  5. Заблокувати користувача → логін → 403;
  6. Розблокувати → логін працює знову;
  7. Спробувати заблокувати себе → помилка 400;
  8. Перевірити темну тему таблиці.
* [ ] `dotnet test`, `ng test`, `ng build` — зелені; зафіксувати фактичний baseline після Stage 24.

---

## 🚫 Поза межами Stage 25

* Видалення користувачів (фізичне видалення рядка) — лише м'яке блокування через `Blocked`.
* Імпорт/експорт користувачів, массові операції, відновлення видалених.
* Двофакторна аутентифікація, скидання паролю через email, редагування профілю іншого користувача (крім ролі/статусу).
* Аудит-хто-коли-змінив-статус/роль (може додано у Stage 23/аудит-лог).
* Самостійна активація користувачем без адміністратора (залишається за Stage 18.5).
* Розширена адмін-панель ( моніторинг, логи, налаштування системи) — наступні етапи.

---

## ✅ Критерії готовності

* [ ] У `UserStatus` додано `Blocked`; міграція застосована; `Login` відхиляє заблокованих (`403`).
* [ ] `UsersController` з `[Authorize(Roles = "Admin")]`: список, деталі, активування, блокування, розблокування, зміна ролі.
* [ ] Захист від самоблокування і самостійної зміни ролі (400).
* [ ] Фронтенд-сторінка `/admin/users` з таблицею, фільтрами, пагінацією, діями та модалками підтвердження; українські тексти.
* [ ] Пункт меню «Користувачі» у сайдбарі лише для `Admin`; маршрут захищений.
* [ ] Таблиця консистентна у світлій і темній темах; порожні стани та скелетони присутні.
* [ ] Усі backend і frontend тести зелені; `dotnet test`, `ng test`, `ng build` проходять.
* [ ] `README.md` і `ERP.API.http` оновлено.
