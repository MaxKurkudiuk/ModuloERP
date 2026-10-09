# 🔐 Деталізований план: Автентифікація на фронтенді (Auth UI — Login / Register / Guards)

**Ціль етапу:** Додати відсутню логіку входу та реєстрації в Angular. Наразі фронтенд має лише `authInterceptor`, який очікує токен у `localStorage` (`erp_auth_token`), але ніщо його туди не записує: немає сторінки логіну, гардів роутів, а хедер показує статичні «Користувач»/«Роль» із неробочою кнопкою «Вийти». Після етапу всі сторінки `AppLayout` вимагатимуть логіну, а складовий модуль (етап 7) запрацює end-to-end без ручного токена.

**Контракт бекенду (етап 3, готовий):** `POST /api/auth/login {email, password}` → `{token, username, role}` / `401`; `POST /api/auth/register {username, email, password, role}` → та ж форма / `409`. Роль у запиті реєстрації — числом (`0=Admin`, `1=Manager`, `2=WarehouseWorker`, бо `JsonStringEnumConverter` не підключено), у відповідях — рядком. JWT живе 60 хвилин.

---

### 1. Створення AuthService та моделей (`core/`)
* [x] У папці `src/app/core/models/` створити `auth.models.ts`:
  ```typescript
  export interface AuthUser { token: string; username: string; role: string; }
  export interface LoginRequest { email: string; password: string; }
  export interface RegisterRequest { username: string; email: string; password: string; role: number; }
  ```
  *(camelCase — ASP.NET серіалізує `AuthResponseDto` саме так).*
* [x] У папці `src/app/core/services/` створити `auth.service.ts` (`providedIn: 'root'`, через `inject(ApiService)` та `inject(Router)` — не напряму `HttpClient`, щоб зберегти базовий URL та інтерцептор):
  * `login(email, password)` — `POST auth/login`, зберігає `{token, username, role}` у `localStorage` під ключем `erp_auth_token` (той самий ключ, що читає `authInterceptor`) та виставляє сигнал `currentUser`.
  * `register(username, email, password, role)` — `POST auth/register`, та ж персистентність.
  * `logout()` — чистить сховище та сигнал, навігує на `/login`.
  * `currentUser = signal<AuthUser | null>(...)` з відновленням із `localStorage` у конструкції; `isAuthenticated = computed(() => currentUser() !== null)`.

### 2. Створення auth guard (`core/guards/`)
* [x] У папці `src/app/core/guards/` створити `auth.guard.ts` (`CanActivateFn`):
  ```typescript
  export const authGuard: CanActivateFn = (route, state) => {
    const auth = inject(AuthService);
    const router = inject(Router);
    return auth.isAuthenticated()
      ? true
      : router.createUrlTree(['/login'], { queryParams: { returnUrl: state.url } });
  };
  ```

### 3. Сторінка входу (`features/auth/pages/login/`)
* [x] Згенерувати standalone-компонент (OnPush, сигнали — за конвенціями рефакторингу 7.1–7.3):
  ```bash
  ng g c features/auth/pages/login
  ```
* [x] Імпортувати `ReactiveFormsModule`, `UiButton`, `UiInput`. Форма: email (required + email), password (required, minLength 8 — як `RegisterRequestDto`).
* [x] Сабміт: `authService.login(...)` → навігація на `returnUrl ?? '/dashboard'`; `401` → «Невірний email або пароль»; стан `isLoading` на кнопці.
* [x] Посилання «Немає акаунта? Зареєструватися» → `/register`.

### 4. Сторінка реєстрації (`features/auth/pages/register/`)
* [x] Згенерувати компонент за тим самим шаблоном:
  ```bash
  ng g c features/auth/pages/register
  ```
* [x] Поля: username (required), email, password, вибір ролі (нативні radio: Адмін / Менеджер / Працівник складу → `0/1/2`).
* [x] Сабміт: `authService.register(...)` → навігація як у логіну; `409` → «Цей email вже зареєстровано».
* [x] Посилання «Вже є акаунт? Увійти» → `/login`.

### 5. Роутинг: публічні сторінки + захист `AppLayout`
* [x] У `src/app/app.routes.ts` додати `/login` та `/register` **поза** `AppLayout` (повноекранні, без сайдбару).
* [x] На батьківський маршрут `''` з `AppLayout` повісити `canActivate: [authGuard]` — дашборд і лінивий `inventory` (та всі майбутні модулі) стануть захищеними одним рядком.

### 6. Живий хедер (username / роль / вихід)
* [x] У `Header` заінжектити `AuthService`: замінити статичні «Користувач»/«Роль» на `currentUser()?.username` / `currentUser()?.role`.
* [x] Кнопку «Вийти» прив'язати до `logout()`.
* [x] Оновити `header.spec.ts` стабом `AuthService` (патерн `useValue`, як у спеках складу).

### 7. Спеки та збірка
* [x] Написати спеки для `AuthService` (стаб `ApiService`), guard (перевірка редіректу без токена) та обох сторінок (стаб `AuthService`).
* [x] Перевірити: `npx ng build` без попереджень; `npx ng test --watch=false` — нові спеки зелені, жодна раніше-зелена не паламалася.

### 8. Ручна перевірка end-to-end (замість токена вручну)
* [x] Без токена відкрити `/inventory` → редірект на `/login?returnUrl=%2Finventory`.
* [x] Увійти як `admin@erp.local` → повернення на `/inventory`, список складів завантажується з БД.
* [x] «Додати склад» через модалку працює (роль Admin).
* [x] Зареєструвати Manager через `/register` → автовхід; «Вийти» повертає на `/login`.
