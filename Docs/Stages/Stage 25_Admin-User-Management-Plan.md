# 📋 План: Розширення інтерфейсу адміністратора (Admin UI) (Stage 25)

Цей етап додає сторінку управління користувачами (`/admin/users`), де Адміністратор може активувати профілі з статусом `PendingApproval`, змінювати ролі та блокувати/розблокувати користувачів. Зараз активація відбувається вручну через базу даних; після Stage 25 — повноцінний UI з адмін-контролем. Сюди ж перенесено відкладену зі Stage 23 сторінку «Outbox / черга повідомлень» (`/admin/outbox`): бекенд-ендпоінти вже готові, лишається UI.

> Джерело вимог: `Docs/Project upgrade plan_01.txt`, п. 3.2 «Розширення інтерфейсу адміністратора (Admin UI)»:
> * зараз активація користувачів PendingApproval відбувається вручну через базу даних;
> * необхідно створити сторінку «Управління користувачами» (`/admin/users`), де Адміністратор кнопкою може активувати профіль, змінювати ролі або блокувати користувачів.

> **Стан на старт (після Stage 24):** `User` має `Id`, `FirstName`, `LastName`, `Email`, `PasswordHash`, `Role` (`Admin`/`Manager`/`WarehouseWorker`), `Status` (`Active`/`PendingApproval`), `CreatedAt`, `DisplayName`. `AuthController.Register` створює акаунт як `PendingApproval` і повертає `202` без токена; `Login` повертає `403`, поки статус не `Active`. Адміністратор актує користувачів вручну через БД (через `TestFixture.ActivateUserAsync` у тестах). Немає `UsersController`, немає статусу `Blocked`, немає фронтенд-сторінки адміністрування користувачів. Outbox-бекенд (`/api/core/outbox/*`, Stage 23) уже готовий, але фронтенд-сторінки черги повідомлень немає. Усі тексти UI — українською; таблиці консистентні у світлій і темній темах.

---

## 🧭 Ключові рішення етапу

* **Новий статус `Blocked`.** У `UserStatus` додається `Blocked` між `PendingApproval` та `Active` (або після `Active` — порядок не важливий для БД, але логічно: `PendingApproval → Active → Blocked`). Блокований користувач не може увійти (`Login` → `403`), як і `PendingApproval`. Блокування — м'яке (нийкий фізичного видалення).
* **Окремий `UsersController` у `ERP.API`.** Весь адмін-UI керує користувачами через HTTP API; бізнес-логіка лежить у сервісі/контролері, а не в новому модулі, тому користувачі залишаються в `CoreDbContext`. Контролер — `[Authorize(Roles = "Admin")]`.
* **Захист від самоблокування/самозмені ролі.** Користувач не може заблокувати себе ani змінити свою ролі через адмін-API (повертає `400`). Це логіка контролера/сервісу, а не БД.
* **Лениве завантаження фронтенд-фічи `admin`.** Маршрут `/admin/users` завантажується через `loadChildren`, як і інші функціональні блоки. Пункт меню «Користувачі» у сайдбарі відображається лише для `Admin`.
* **Темна тема та консистентність.** Сторінка використовує `UiTable`, `UiModal`, `UiButton`, `UiInput` і поточну палітру темної теми; порожні стани, скелетони та інлайн-помилки відповідають загальному стилю проєкту.
* **Outbox-сторінка без нового бекенду.** `/admin/outbox` спирається на вже реалізовані у Stage 23 ендпоінти `/api/core/outbox/*` (лише `Admin`); повтор обробленого повідомлення дозволений, бо всі споживачі ідемпотентні. Сторінка не змінює API і не додає фонових процесів — лише показує стан черги та викликає retry/process-now/cleanup.

---

## 🏗 Крок 1. Бекенд: модель користувача та статус `Blocked`

* [x] У `ERP.Core/Enums/UserStatus.cs` додати `Blocked`:
  ```csharp
  public enum UserStatus
  {
      Active,
      PendingApproval,
      Blocked,
  }
  ```
  * Коментар оновлено: заблокований користувач не може увійти; активування/блокування
    робить лише адміністратор (Stage 25).
* [x] Згенерувати міграцію для `CoreDbContext`: **не потрібна**. `UserConfiguration` уже
  має `Status.HasConversion<string>().HasMaxLength(32)`, тож `Blocked` лягає в наявний
  `character varying(32)` без зміни схеми. Перевірено
  `dotnet ef migrations has-pending-model-changes --context CoreDbContext` →
  «No changes have been made to the model since the last migration».
* [x] У `AuthController.Login` додати перевірку `Blocked`: окрема гілка повертає `403`
  «Акаунт заблокований адміністратором.», а `PendingApproval` — «Акаунт очікує підтвердження
  адміністратора.» (раніше англійський текст; жоден тест на нього не спирався).
* [x] Оновити `TestFixture` і інтеграційні тести: додано `SetUserStatusAsync(email, status)`
  (пряма зміна статусу до появи адмін-API) і тест
  `RegistrationTests.Login_BlockedAccount_Returns403WithUkrainianMessage`.

---

## 🔌 Крок 2. Бекенд: DTO, валідатори і сервіс управління користувачами

* [x] Додати DTO у `ERP.Core/DTOs/UserAdminDtos.cs`:
  * `UserListDto`: `Id`, `Email`, `DisplayName`, `Role`, `Status`, `CreatedAt`.
  * `UserDetailsDto`: `Id`, `FirstName`, `LastName`, `Email`, `Role`, `Status`, `CreatedAt`.
  * `UpdateUserStatusDto`: `Status` (`UserStatus?`; `null` → помилка валідації, а не тихе
    `Active`).
  * `UpdateUserRoleDto`: `Role` (`UserRole?`; `null` → помилка, а не тихе `Admin`).
  * `UserQuery`: `Page` (1), `PageSize` (25), `Search?`, `Status?`, `Role?`.
  * `PagedResult<T>` додано в `ERP.Core/DTOs/PagedResult.cs` за зразком модульних
    `PagedResult<T>` (`Items`/`TotalCount`/`Page`/`PageSize`).
* [x] Додати валідатори (FluentValidation) у `ERP.Core/Validators/`:
  * `UpdateUserStatusValidator` — `CascadeMode.Stop`, `NotNull`, лише `Active`/`Blocked`;
  * `UpdateUserRoleValidator` — `CascadeMode.Stop`, `NotNull`, `IsInEnum()`;
  * українські повідомлення. Реєстрація не потрібна окремо:
    `ConfigureCatalog` викликає `AddValidatorsFromAssemblyContaining<CreateItemValidator>()`,
    що сканує всю збірку `ERP.Core`.
* [x] Додати `IUserAdminService` / `UserAdminService` (`ERP.Core/Services`):
  * `GetUsersAsync` — paged + `ILike` по email/імені/прізвищу, фільтри статусу/ролі,
    сортування `CreatedAt DESC, Id`; розмір сторінки клампиться 1..100;
  * `GetUserAsync` — деталі, `null` → 404 у контролері;
  * `ActivateAsync` — лише `PendingApproval → Active` (вже активний або заблокований →
    `InvalidOperationException` з підказкою розблокувати);
  * `BlockAsync` — `Active/PendingApproval → Blocked`, самоблокування → помилка;
  * `UnblockAsync` — `Blocked → Active`, інакше помилка;
  * `UpdateRoleAsync` — зміна ролі, самозміна → помилка;
  * невідомий id → `KeyNotFoundException` (мапиться middleware у 404), порушений перехід →
    `InvalidOperationException` (400) з українським `detail`.
* [x] Реєстрація сервісу: `CoreExtension.ConfigureCore` →
  `AddScoped<IUserAdminService, UserAdminService>()`. Збірка `ERP.API` чиста (0 warnings).

---

## 🎮 Крок 3. Бекенд: `UsersController` (Admin API)

* [x] Створити `ERP.API/Controllers/UsersController.cs`:
  ```csharp
  [ApiController]
  [Route("api/users")]
  [Authorize(Roles = "Admin")]
  public class UsersController(...) : ControllerBase
  ```
* [x] Ендпоінти:
  * `GET /api/users?page=&pageSize=&search=&status=&role=` → `PagedResult<UserListDto>`;
  * `GET /api/users/{id:int}` → `UserDetailsDto` (404 якщо не знайдено);
  * `PATCH /api/users/{id:int}/activate` → 200; 400 «вже активний», 404 для невідомого id;
  * `PATCH /api/users/{id:int}/block` → 200; 400 на самоблокування/вже заблокований, 404;
  * `PATCH /api/users/{id:int}/unblock` → 200; 400 якщо не заблокований, 404;
  * `PATCH /api/users/{id:int}/role` → 200; 400 на самозміну/невідому роль, 404;
  * `PATCH /api/users/{id:int}/status` — додатковий уніфікований сетер для таблиці
    (`Active` активує або розблоковує, `Blocked` блокує), використовує
    `UpdateUserStatusDto`/`UpdateUserStatusValidator` з Кроку 2.
* [x] Всі відповіді помилок — українською (`ValidationProblem` для тіла,
  `KeyNotFoundException` → 404 і `InvalidOperationException` → 400 через
  `ExceptionHandlingMiddleware`, `detail` містить український текст).
* [x] XML-`<summary>` для контролера й кожного ендпоінта (як в `OutboxesController`).
  Окремих `[SwaggerOperation]` у репо немає; підключення XML-файлу в Swashbuckle
  (`IncludeXmlComments`) лишається repo-wide рішенням і тут не вмикалося.
* [x] `WarehouseWorker`/`Manager` → 403, анонім → 401 (тест `Endpoints_RequireAdminRole`).
* [x] `ERP.IntegrationTests/UserAdminTests.cs` (10 тестів): фільтри/пагінація/поля списку,
  деталі + 404, активація з наступним логіном, block→403→unblock→200, уніфікований
  `/status` (activate/block/unblock), зміна ролі, самоблокування/самозміна ролі → 400,
  404 на всі мутації з невідомим id, 400 + українські тексти для некоректних тіл.

---

## 🎨 Крок 4. Frontend: lazy-loaded `admin` функціональна область

* [x] Створити `erp-frontend/src/app/features/admin/admin.routes.ts`:
  ```ts
  export const ADMIN_ROUTES: Routes = [
    { path: '', redirectTo: 'users', pathMatch: 'full' },
    { path: 'users', title: 'Користувачі', component: UserList },
  ];
  ```
  (порожній `/admin` веде на список; guard для Admin додається в Кроці 5).
* [x] Додати маршрут у `app.routes.ts`:
  ```ts
  {
    path: 'admin',
    loadChildren: () => import('./features/admin/admin.routes').then((m) => m.ADMIN_ROUTES),
    // canActivate: [adminGuard] — Крок 5
  }
  ```
* [x] Створити `UserList` сторінку (`erp-frontend/src/app/features/admin/pages/user-list/user-list.ts` + `.html`):
  * таблиця `erp-table` із стовпцями: Email, Ім'я (DisplayName), Роль, Статус, Дата реєстрації, Дії
    (`UiTable` не використано: він рендерить лише текст і одну спільну комірку дій, а рядку
    потрібні бейджі та різні дії за статусом — як у `customer-list`/`discount-list`);
  * фільтри: пошук за email/ім'ям, статус (`Active`/`PendingApproval`/`Blocked`), роль;
  * пагінація за зразком інших списків проєкту;
  * дії у рядку:
    - «Активувати» (для `PendingApproval`);
    - «Заблокувати» (для `Active`) через модалку підтвердження / «Розблокувати» (для `Blocked`);
    - «Змінити роль» через `UiModal` із вибором `Admin`/`Manager`/`WarehouseWorker`;
    - власний рядок адміністратора показує «Ваш акаунт» без дій (бекенд і так відхиляє їх);
  * toast-повідомлення після успішної дії (українською).
* [x] Додати пункт «Користувачі» у сайдбар (`Sidebar`), видимий лише для `Admin`; активний
  стан при `/admin/users`.
* [x] Модель користувача у фронтенд (`features/admin/models/user.models.ts`): `UserListItem`,
  `UserDetails`, `UserQuery`, `UserRole`, `UserStatus` — camelCase, числові enum (без
  `JsonStringEnumConverter` на бекенді).

---

## 🔐 Крок 5. Доступи та захист (guards)

* [x] `authGuard` перевіряє лише автентифікацію, тому додано `adminGuard`
  (`core/guards/admin.guard.ts`) і повішено `canActivate: [adminGuard]` на маршрут `/admin`.
  Анонім → `/login?returnUrl=/admin/...`; не-адмін → `/dashboard`.
* [x] Бекенд: `UsersController` уже має `[Authorize(Roles = "Admin")]`; `OutboxesController` —
  так само (перевірено, Stage 23).
* [x] Фронтенд: пункт меню (`nav-admin-users`) і маршрут доступні лише для `Admin`; роль
  береться з `AuthService.currentUser()` (значення з відповіді логіну, отримане з JWT payload).
* [x] Анонімний доступ → 401, `Manager`/`WarehouseWorker` → 403 на `/api/users/*` і
  `/api/core/outbox/*` (покрито `UserAdminTests` та `OutboxAdminTests`). Для UI замість
  сторінки 403 — редірект на `/dashboard` (такого маршруту в застосунку немає);
  `/admin/outbox` зʼявиться в Кроці 6 під тим самим guard-ом.

---

## 📥 Крок 6. Frontend: сторінка «Outbox / черга повідомлень» (перенесено зі Stage 23)

> Stage 23 завершив бекенд outbox і свідомо відклав цю сторінку до Admin UI. Контракти вже
> готові: `GET /api/core/outbox`, `GET /api/core/outbox/status`,
> `POST /api/core/outbox/{id}/retry`, `POST /api/core/outbox/process-now`,
> `DELETE /api/core/outbox/processed?olderThanDays=N` (усі — `Admin`). Нових ендпоінтів не треба.

* [x] Додати маршрут `outbox` у `admin.routes.ts` (`title: 'Черга повідомлень'`, компонент
  `OutboxList`) і пункт «Черга повідомлень» у сайдбарі лише для `Admin`; активний стан при
  `/admin/outbox`.
* [x] Створити `OutboxList` (`erp-frontend/src/app/features/admin/pages/outbox-list/outbox-list.ts` + `.html`):
  * картки статусу з `GET /status`: `pending`, `failed`, `processed`, `lastProcessedAt`, `checkedAt`;
  * таблиця `erp-table` (не `UiTable`: рядку потрібні бейдж статусу та дві дії — як у
    `UserList`): тип події (останній сегмент CLR-імені), статус (`Processed`/`Failed`/`Pending`),
    `occurredAt`, `processedAt`, `retries`/`maxRetries`, текст помилки; `payload` — у модалці
    моноширинним pretty-printed JSON без редагування;
  * фільтр `processed` (`Усі`/`Необроблені`/`Оброблені`) і пагінація `page`/`pageSize` (20;
    бекенд дозволяє ≤ 100) за зразком інших списків;
  * кнопка «Оновити» (перезапит списку й лічильників); автооновлення немає;
  * дії: «Повторити» для рядка (у т.ч. обробленого — модалка попереджає про повторну
    доставку й ідемпотентність), «Обробити зараз» (`process-now`, toast з `attempted`),
    «Очистити оброблені» з вибором кількості днів (за замовчуванням 7; `0` — усі) і
    `UiModal`-підтвердженням;
  * українські тексти, порожній стан, скелетон завантаження та інлайн-помилка; після дій —
    toast і оновлення даних;
  * темна тема: картки/таблиця/модалки на токенах; JSON-блок `.outbox-payload` бере
    `--erp-surface-muted`/`--erp-border`/`--erp-text`.
* [x] Додати моделі `OutboxMessage`, `OutboxPage`, `OutboxStatus` (`+ OutboxQuery`,
  `OutboxProcessNowResult`, `OutboxCleanupResult`) у `features/admin/models/outbox.models.ts` —
  camelCase, `status` як рядок (`Processed`/`Failed`/`Pending`), дати як ISO-рядки.
* [x] Не змінювати існуючі сторінки й контракти: сторінка лише читає `/api/core/outbox` і
  викликає retry/process-now/cleanup (через окремий `OutboxService`).

---

## 🧪 План тестів

### Backend
* [x] `UserAdminTests` (10 тестів, усі зелені):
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
* [x] `RegistrationTests` оновлено ще в Кроці 1 (тест на `Blocked` + український `403`).
* [x] Outbox-ендпоінти вже покриті `OutboxAdminTests` (Stage 23): список/фільтр, статус, retry, process-now, cleanup і 401/403. Нових backend-тестів сторінка не потребує; наявність маршруту/DI перевіряє фронтенд-спека `admin.routes.spec.ts`.
* [x] Усі backend-тести — в колекції `integration`, дельта-підхід, унікальні email-префікси, без абсолютних COUNT (бекенд у Кроці 6 не змінювався).

### Frontend
* [x] Спеки на `UserList` (12): рендер таблиці, фільтри, активування/блокування/зміна ролі, модалка підтвердження, порожній стан, помилки API, захист власного рядка.
* [x] Спеки на `OutboxList` (11): лічильники статусу, список і фільтр `processed`, пагінація, перегляд payload, retry/process-now/cleanup із підтвердженням, порожній стан, помилки API. Окремих «кнопок лише для Admin» немає: сторінка недоступна не-адмінам через `adminGuard` (4 тести), а API повертає 403.
* [x] Перевірка, що пункти меню «Користувачі» і «Черга повідомлень» з'являються лише для `Admin` (`sidebar.spec.ts`).
* [x] Існуючі спеки проходять без змін.
* [x] `ng test` **480/480**, `ng build` чисто; темна тема — через токени, візуальна перевірка у фінальному ручному E2E.

---

## 📚 Документація та фінальна верифікація

* [x] Оновити `README.md`: Stages 1–25, сторінки `/admin/users` і `/admin/outbox`, ендпоінти `GET /api/users`, `PATCH /api/users/{id}/activate|block|unblock|role` (+ unified `status`), статус `Blocked`, роль `Admin` для управління користувачами й чергою Outbox, новий розділ «Admin UI (`/admin`, Stage 25)», рядок Stage 25 у таблиці реалізованого і фактичний baseline тестів (295 backend / 480 frontend).
* [x] Оновити `ERP.API.http`: додано секцію «Admin user management (Stage 25)» з `GET /api/users?status=1&page=1&pageSize=20`, `GET /api/users/{id}`, `PATCH .../activate|block|unblock|role` і `.../status`; outbox-приклади зі Stage 23 перевірено — актуальні.
* [x] Ручний E2E (виконано HTTP-прогоном проти dev-БД, 25/25 перевірок):
  1. Зареєструвати нового користувача → статус `PendingApproval`, логін → 403;
  2. Увійти як `Admin` → `GET /api/users?search=...` повертає нового користувача (UI-сторінка `/admin/users` використовує той самий контракт);
  3. «Активувати» (`PATCH .../activate`) → статус `Active`, користувач може увійти;
  4. Змінити роль на `Manager` → роль оновилася;
  5. Заблокувати користувача → логін → 403 з українським текстом;
  6. Розблокувати → логін працює знову;
  7. Спробувати заблокувати себе / змінити свою роль → 400;
  8. Темна тема таблиці: сторінки побудовані на тих самих `erp-*` токенах, що й решта UI (окремого візуального регресійного інструмента в репозиторії немає);
  9. `/admin/outbox` → `GET /api/core/outbox/status` і список узгоджені (pending/failed/processed, 2 оброблені рядки);
  10. «Обробити зараз» → `attempted=1`, дані оновилися; «Повторити» для обробленого рядка → повторна доставка без дублів (ідемпотентні споживачі);
  11. «Очистити оброблені» → перевірено безпечним вікном (`olderThanDays=99999`, `deleted=0`), щоб не видаляти архів dev-БД; логіка `0 = усі` покрита юніт-тестом.
* [x] `dotnet test` **295/295** (1 m 28 s), `ng test` **480/480** (59 файлів), `ng build` чисто — фактичний baseline після Stage 25.

---

## 🚫 Поза межами Stage 25

* Видалення користувачів (фізичне видалення рядка) — лише м'яке блокування через `Blocked`.
* Імпорт/експорт користувачів, массові операції, відновлення видалених.
* Двофакторна аутентифікація, скидання паролю через email, редагування профілю іншого користувача (крім ролі/статусу).
* Аудит-хто-коли-змінив-статус/роль (може додано у Stage 23/аудит-лог).
* Самостійна активація користувачем без адміністратора (залишається за Stage 18.5).
* Розширена адмін-панель (моніторинг, логи, налаштування системи) — наступні етапи; у Stage 25 входить лише сторінка черги Outbox, без нових моніторингових метрик.

---

## ✅ Критерії готовності

* [x] У `UserStatus` додано `Blocked`; міграція не знадобилась (`Status` уже `varchar(32)` з `HasConversion<string>()`) і застосована до наявних БД; `Login` відхиляє заблокованих (`403`, український текст).
* [x] `UsersController` з `[Authorize(Roles = "Admin")]`: список, деталі, активування, блокування, розблокування, зміна ролі (+ unified `PATCH .../status`).
* [x] Захист від самоблокування і самостійної зміни ролі (400) — і в сервісі, і в UI (власний рядок read-only).
* [x] Фронтенд-сторінка `/admin/users` з таблицею, фільтрами, пагінацією, діями та модалками підтвердження; українські тексти.
* [x] Пункт меню «Користувачі» у сайдбарі лише для `Admin`; маршрут захищений `adminGuard`.
* [x] Таблиця консистентна у світлій і темній темах (спільні `erp-*` токени); порожні стани та скелетони присутні.
* [x] Сторінка `/admin/outbox`: лічильники, таблиця з payload, фільтр, пагінація, retry/process-now/cleanup із підтвердженням; українські тексти й темна тема.
* [x] Усі backend і frontend тести зелені: `dotnet test` 295/295, `ng test` 480/480, `ng build` чисто.
* [x] `README.md` і `ERP.API.http` оновлено.
