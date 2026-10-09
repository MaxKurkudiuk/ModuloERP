# 📦 Деталізований план: Розробка Модуля Складу (Inventory) — Frontend

**Ціль етапу:** Створити ізольовані Angular-сторінки для управління складами та залишками товарів, налаштувати підключення через Lazy Loading, інтегрувати створені раніше універсальні UI-компоненти та зв'язати їх з API бекенду.

---

### 1. Створення структури та генерація компонентів модуля
* [x] У папці `src/app/features/inventory/` створити базову структуру для сторінок складу.
* [x] За допомогою Angular CLI згенерувати компоненти сторінок та сервіс:
  ```bash
  ng g c features/inventory/pages/warehouse-list --standalone
  ng g c features/inventory/pages/stock-management --standalone
  ng g s features/inventory/services/inventory
  ```

### 2. Реалізація Складського Сервісу (`inventory.service.ts`)
* [x] Впровадити `HttpClient` у створений сервіс.
* [x] Написати методи для взаємодії з бекендом, використовуючи типи даних (інтерфейси), що відповідають DTO з бекенду:
  * `getWarehouses()` — повертає `Observable<WarehouseDto[]>` з ендпоінту `api/warehouses`.
  * `createWarehouse(warehouse: any)` — надсилає `POST` запит на створення складу.
  * `getStocks(warehouseId: number)` — отримує залишки товарів для конкретного складу з `api/stocks/{warehouseId}`.
  * `adjustStock(dto: any)` — надсилає дані про прийом або списання товару на `api/stocks/adjust`.

### 3. Налаштування Lazy Loading для модуля Складу
* [x] У папці `src/app/features/inventory/` створити файл маршрутів `inventory.routes.ts`:
  ```typescript
  import { Routes } from '@angular/router';
  import { WarehouseListComponent } from './pages/warehouse-list/warehouse-list.component';
  import { StockManagementComponent } from './pages/stock-management/stock-management.component';

  export const INVENTORY_ROUTES: Routes = [
    { path: '', component: WarehouseListComponent },
    { path: ':id/stocks', component: StockManagementComponent }
  ];
  ```
* [x] Переконатися, що у головному файлі маршрутів системи `src/app/app.routes.ts` цей модуль підключений через «ліниве завантаження», як ми планували на етапі дизайну архітектури.

### 4. Верстка сторінки Складів (`warehouse-list`)
* [x] Імпортувати в `WarehouseListComponent` універсальні компоненти зі спільного шару: `UiTableComponent`, `UiButtonComponent`, `UiModalComponent`, `UiInputComponent` та `ReactiveFormsModule`.
* [x] У файлі `.ts` підписатися на метод сервісу `getWarehouses()` та зберегти дані в масив. Визначити конфігурацію колонок для таблиці (Назва, Локація, Дії).
* [x] У файлі `.html` вивести дані через `<app-ui-table>`. Додати кнопку «Додати склад», яка відкриває `<app-ui-modal>` із реактивною формою для введення назви та адреси нового складу.

### 5. Верстка сторінки Залишків та Управління Товарним Балансом (`stock-management`)
* [ ] У `StockManagementComponent` реалізувати зчитування `id` обраного складу з URL-адреси за допомогою `ActivatedRoute`.
* [ ] Викликати метод сервісу `getStocks(warehouseId)` для відображення таблиці залишків товарів на цьому конкретному складі (Код товару, Назва, Наявна кількість).
* [ ] Створити кнопку «Провести операцію (Прийом/Списання)», яка відкриватиме модальне вікно. У формі вікна зробити вибір товару (dropdown), введення кількості та вибір типу операції.

### 6. Додавання навігації у Головний Сайдбар (Sidebar)
* [ ] Відкрити компонент сайдбару `src/app/layout/sidebar/sidebar.component.html`.
* [ ] Оновити посилання для складу, вказавши правильний шлях до лінивого модуля:
  ```html
  <a routerLink="/inventory" routerLinkActive="bg-slate-800 text-blue-400" class="flex items-center px-4 py-3 text-gray-300 rounded-md transition-colors">
    <span>📦 Складський облік</span>
  </a>
  ```

### 7. Комплексне тестування інтерфейсу Складу
* [ ] Запустити бекенд та фронтенд одночасно.
* [ ] Перейти в браузері до розділу «Складський облік». Перевірити, чи успішно завантажився список складів із бази даних.
* [ ] Створити новий склад через модальне вікно та переконатися, що таблиця автоматично оновилася.
* [ ] Клікнути на склад, перейти на сторінку його залишків і спробувати додати товар через форму «Прийом/Списання». Перевірити, чи відображаються нові дані у таблиці без перезавантаження сторінки.
