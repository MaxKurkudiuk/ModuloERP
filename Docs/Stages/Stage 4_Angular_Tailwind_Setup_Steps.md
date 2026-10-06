# 🎨 Деталізований план: Ініціалізація та UI-каркас фронтенду (Angular + Tailwind)

**Ціль етапу:** Створити Angular проєкт на базі Standalone-компонентів, повністю інтегрувати Tailwind CSS та побудувати базовий каркас інтерфейсу (App Shell) із сайдбаром та верхньою панеллю.

---

### 1. Ініціалізація проєкту Angular
* [x] Переконатися, що на комп'ютері встановлено актуальну версію **Node.js** та **Angular CLI**.
* [x] У кореневій папці вашого репозиторію (поруч із папкою бекенду) запустити команду створення нового проєкту:
  ```bash
  ng new erp-frontend --standalone --routing --style=css
  ```
  *(Обираємо Standalone-архітектуру без модулів `NgModule` та стандартний CSS, оскільки стилізація буде на Tailwind)*.
* [x] Перейти до папки створеного проєкту:
  ```bash
  cd erp-frontend
  ```

### 2. Встановлення та налаштування Tailwind CSS
> ℹ️ Реалізовано на **Tailwind CSS v4** (CSS-first конфігурація): замість `tailwind.config.js` + `@tailwind` директив використовується `@import "tailwindcss"` у `styles.css` та плагін `@tailwindcss/postcss` у `.postcssrc.json`. Детекція класів автоматична — окремий config-файл не потрібен.
* [x] Встановити Tailwind CSS, PostCSS та Autoprefixer через npm:
  ```bash
  npm install -D tailwindcss postcss autoprefixer
  ```
* [x] Ініціалізувати конфігураційний файл Tailwind:
  ```bash
  npx tailwindcss init
  ```
* [x] Відкрити створений файл `tailwind.config.js` та вказати шляхи до всіх файлів Angular, де будуть використовуватися класи Tailwind:
  ```javascript
  /** @type {import('tailwindcss').Config} */
  module.exports = {
    content: [
      "./src/**/*.{html,ts}",
    ],
    theme: {
      extend: {},
    },
    plugins: [],
  }
  ```
* [x] Відкрити глобальний файл стилів `src/styles.css` та додати директиви Tailwind на самий початок файлу:
  ```css
  @tailwind base;
  @tailwind components;
  @tailwind utilities;
  ```

### 3. Створення базової структури папок для архітектури
* [x] Усередині папки `src/app/` створити таку структуру директорій для підтримки масштабованості:
  * `core/` — для глобальних сервісів, інтерцепторів та гардів (Auth, API-сервіси).
  * `shared/` — для універсальних UI-компонентів (таблиці, кнопки, модалки).
  * `features/` — для бізнес-модулів (inventory, sales, dashboard).
  * `layout/` — для компонентів каркаса сайту (sidebar, header, app-layout).

### 4. Генерація компонентів каркаса (Layout)
* [x] Згенерувати три базові компоненти для зовнішнього вигляду системи:
  ```bash
  ng g c layout/sidebar
  ng g c layout/header
  ng g c layout/app-layout
  ```

### 5. Верстка компонентів каркаса за допомогою Tailwind
* [ ] **Sidebar Component (`sidebar.component.html`):** Створити фіксовану ліву панель (`w-64 h-screen bg-slate-900 text-white`), додати логотип системи, ім'я проєкту та список посилань для навігації за допомогою `routerLink` та `routerLinkActive` (наприклад: Дашборд, Склад, Продажі).
* [ ] **Header Component (`header.component.html`):** Верстка верхньої панелі (`h-16 bg-white border-b flex items-center justify-between px-6`), де відображатиметься поточний розділ, ім'я залогіненого користувача (із зазначенням його ролі) та кнопка «Вийти».
* [ ] **App Layout Component (`app-layout.component.html`):** Об'єднати все в єдину сітку. Сайдбар ліворуч, а праворуч — робоча зона, яка містить Хедер та динамічний тег `<router-outlet></router-outlet>` для завантаження сторінок:
  ```html
  <div class="flex h-screen bg-slate-100">
    <app-sidebar></app-sidebar>
    <div class="flex-1 flex flex-col overflow-hidden">
      <app-header></app-header>
      <main class="flex-1 overflow-x-hidden overflow-y-auto p-6">
        <router-outlet></router-outlet>
      </main>
    </div>
  </div>
  ```

### 6. Налаштування базового роутингу (App Routing)
* [ ] Згенерувати пустий компонент-заглушку для головної сторінки:
  ```bash
  ng g c features/dashboard
  ```
* [ ] Відкрити файл `src/app/app.routes.ts` та налаштувати відображення дашборду всередині нашого каркаса `AppLayoutComponent`:
  ```typescript
  import { Routes } from '@angular/router';
  import { AppLayoutComponent } from './layout/app-layout/app-layout.component';
  import { DashboardComponent } from './features/dashboard/dashboard.component';

  export const routes: Routes = [
    {
      path: '',
      component: AppLayoutComponent,
      children: [
        { path: '', redirectTo: 'dashboard', pathMatch: 'full' },
        { path: 'dashboard', component: DashboardComponent }
      ]
    }
  ];
  ```

### 7. Запуск та перевірка UI
* [ ] Очистити файл `src/app/app.component.html`, залишивши в ньому лише один головний тег:
  ```html
  <router-outlet></router-outlet>
  ```
* [ ] Запустити локальний сервер Angular:
  ```bash
  ng serve -o
  ```
* [ ] Переконатися в браузері за адресою `http://localhost:4200`, що інтерфейс відображається коректно: Tailwind-стилі застосувалися, сайдбар зафіксовано ліворуч, а по центру відображається текст із компонента дашборду.
