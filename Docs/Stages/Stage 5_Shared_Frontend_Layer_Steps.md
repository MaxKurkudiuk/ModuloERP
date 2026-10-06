# 🛠️ Деталізований план: Розробка спільного шару (Shared Frontend Layer)

**Ціль етапу:** Створити перевикористовувані (reusable) UI-компоненти та сервіси на Angular, які уніфікують вигляд таблиць і форм в усіх майбутніх модулях, а також налаштувати автоматичну передачу JWT-токена в API.

---

### 1. Налаштування HttpClient та Глобального API Сервісу
* [x] У файлі `src/app/app.config.ts` підключити провайдер для роботи з HTTP-запитами:
  ```typescript
  provideHttpClient(withInterceptors([authInterceptor]))
  ```
  *(інтерцептор додається в кроці 5.2; наразі підключено базовий `provideHttpClient()`)*
* [x] У папці `src/app/core/services/` створити базовий сервіс для зв'язку з бекендом (`api.service.ts`), який міститиме універсальні методи-обгортки для `get`, `post`, `put`, `delete` з автоматичним підставленням базового URL (`http://localhost:5000/api/`).

### 2. Створення JWT HttpInterceptor (Перехоплювач запитів)
* [x] У папці `src/app/core/interceptors/` створити функціональний інтерцептор `auth.interceptor.ts`.
* [x] Реалізувати логіку: перехоплювач має зчитувати JWT-токен із `localStorage` або Auth-сервісу і, якщо він існує, клонувати поточний HTTP-запит, додаючи заголовок:
  ```text
  Authorization: Bearer <ваш_токен>
  ```

### 3. Розробка універсальної UI-компоненти Кнопки (Button)
* [x] Згенерувати компонент кнопки у спільному шарі:
  ```bash
  ng g c shared/components/ui-button
  ```
* [x] Описати вхідні параметри через `@Input()`: `variant` ('primary' | 'secondary' | 'danger'), `isLoading` (boolean) та `disabled` (boolean).
* [x] Написати шаблони стилів Tailwind у `ui-button.component.html`, які динамічно змінюють класи (наприклад, `bg-blue-600 hover:bg-blue-700` для primary або `bg-red-600` для danger) та відображають іконку завантаження (spinner), якщо `isLoading === true`.

### 4. Розробка універсальної Дата-Таблиці (Data Table)
* [x] Згенерувати компонент таблиці (головний елемент інтерфейсу будь-якої ERP):
  ```bash
  ng g c shared/components/ui-table
  ```
* [x] Описати вхідні параметри (Inputs):
  * `data: any[]` — масив об'єктів (наприклад, список товарів чи замовлень).
  * `columns: { key: string, label: string, type?: string }[]` — конфігурація колонок.
* [x] Реалізувати у `ui-table.component.html` гнучку верстку таблиці за допомогою Tailwind CSS (`min-w-full divide-y divide-gray-200 shadow sm:rounded-lg bg-white`). 
* [x] Використати директиву `*ngFor` для динамічного виведення заголовків (`<thead>`) та рядків даних (`<tbody>`) на основі переданої конфігурації. Додати слот через `<ng-content>` або окремий `@Input()` для кнопок дій (Редагувати/Видалити).

### 5. Створення компонента Модального Вікна (Modal)
* [x] Згенерувати компонент для спливаючих вікон (створення/редагування сутностей):
  ```bash
  ng g c shared/components/ui-modal
  ```
* [x] Використати Tailwind класи для накладання фону (`fixed inset-0 bg-gray-500 bg-opacity-75 flex items-center justify-center z-50`).
* [x] Реалізувати механізм відкриття/закриття за допомогою двостороннього зв'язку (`@Input() isOpen` та `@Output() isOpenChange`).

### 6. Створення універсальних UI-компонентів для Форм (Inputs)
* [x] Згенерувати спільний компонент для текстових полів введення:
  ```bash
  ng g c shared/components/ui-input
  ```
* [x] Інтегрувати підтримку Angular Reactive Forms за допомогою реалізації інтерфейсу `ControlValueAccessor` (або спростити через передачу `FormControl` як `@Input()`).
* [x] Застилізувати поле за допомогою Tailwind (`w-full px-3 py-2 border border-gray-300 rounded-md focus:outline-none focus:ring-2 focus:ring-blue-500`). Додати блок для виведення помилок валідації червоним кольором (`text-red-500 text-sm mt-1`).

### 7. Експорт та тестування спільного шару
* [x] Переконатися, що всі створені компоненти позначені як `standalone: true`.
* [x] Додати створені компоненти у масив `imports` на сторінці `DashboardComponent` для тестування.
* [ ] Перевірити в браузері, чи коректно відображається кастомна таблиця з тестовим масивом даних та чи відпрацьовує відкриття модального вікна по кліку на універсальну кнопку.
