# 📋 План: Експорт звітів та друк (File Generation) (Stage 27)

Цей етап додає генерацію PDF-накладних для замовлень та експорт журналу переміщення товарів (StockMovements) у формати Excel (.xlsx) або .csv. Файли генеруються на бекенді і віддаються фронтенду як завантаження.

> Джерело вимог: `Docs/Project upgrade plan_01.txt`, п. 4.1 «Експорт звітів та друк (File Generation)»:
> * додавання функціоналу генерації PDF-накладних для замовлень та експорту журналів переміщення товарів (StockMovements) у формати Excel (.xlsx) або .csv.

> **Стан на старт (після Stage 26):** є замовлення (`sales."Orders"`), інвойси (Stage 19 Finance), журнал рухів (`inventory."StockMovements"`), Stage 22 read models (`analytics`). Немає жодної функції генерації файлів, бібліотек PDF/Excel, ендпоінтів експорту і кнопок завантаження на фронтенді. Усі тексти UI — українською; існуючі таблиці консистентні у світлій і темній темах.

---

## 🧭 Ключові рішення етапу

* **PDF-накладні — генерація на бекенді, завантаження на фронтенді.** Ендпоінт `GET /api/finance/invoices/{id}/pdf` повертає `application/pdf` із рахунком (Invoice з Stage 19). Фронтенд має кнопку «Завантажити PDF» на сторінці інвойсу/замовлення.
* **Експорт StockMovements — Excel (.xlsx) або CSV.** Ендпоінт `GET /api/stocks/movements/export?format=xlsx|csv&...` із тими ж фільтрами, що й `GET /api/stocks/movements` (склад, тип, дати). Для Excel — бібліотека EPPlus/ClosedXML; для CSV — простий текстовий генератор.
* **Бібліотека PDF — QuestPDF (рекомендовано) або PdfPick.** QuestPDF має добру підтримку .NET 10, fluent API та товаришаз дизайн, який хорошо підходить для накладних. Вибір бібліотеки узгоджується перед стартом коду.
* **Бібліотека Excel — EPPlus.** Підтримує .xlsx без потрібності в Microsoft Office, добре працює на Linux/контейнерах, що важливо для Testcontainers у інтеграційних тестах.
* **Доступ:** генерація PDF інвойсу — `Admin`/`Manager` (як і інший finance); експорт двигуннів — `Admin`/`Manager`/`WarehouseWorker` (як і читання двигуннів).
* **Українські тексти у згенерованих файлах.** Заголовки, лейбли, дати, суми — українською; валюти форматуються як `formatCurrency` (Stage 19).
* **Dark mode не стосується згенерованих файлів** (PDF/Excel — stałый вигляд), але кнопки завантаження на фронтенді дотримуються поточної палітри темної теми.

---

## 🏗 Крок 1. Бекенд: бібліотеки та інфраструктура генерації файлів

> Відхилення: пакети додано в модульні проєкти (`QuestPDF` → `ERP.Modules.Finance.csproj`,
> `EPPlus` → `ERP.Modules.Inventory.csproj`), бо сервіси живуть у цих модулях, а не в `ERP.API`.
> `ERP.API.csproj` уже посилався на обидва модулі. Додатково `Microsoft.Bcl.Cryptography`
> запінено на 10.0.16 в обох проєктах: транзитивна 10.0.2 з нових пакетів має
> CVE-2026-128145 (NU1903).

* [x] Додати пакети (у модульні проєкти, див. примітку):
  * `QuestPDF` (обрано для PDF-накладних) — `ERP.Modules.Finance`;
  * `EPPlus` (обрано для .xlsx) — `ERP.Modules.Inventory`.
* [x] Створити сервіс `IPdfInvoiceService` / `PdfInvoiceService` у `ERP.Modules.Finance/Services`:
  * `GenerateInvoicePdfAsync(invoiceId)` — повертає `byte[]` PDF-накладеної рахунку (номер, статус, дати, покупець, позиції, суми);
  * використовує `FinanceDbContext` (read-only) — інвойс і позиції беруться з незмінного снапшоту, тож `SalesDbContext`/`CoreDbContext` не потрібні.
* [x] Створити сервіс `IStockMovementExportService` / `StockMovementExportService` у `ERP.Modules.Inventory/Services`:
  * `ExportMovementsAsync(query, format)` — повертає `byte[]` у форматі xlsx або csv із тими ж фільтрами, що й журнал рухів (пагінація ігнорується);
  * columns: дата, тип, товар (код/назва), кількість, склад джерела, склад призначення, хто створив, номер/посилання (Reference з Stage 20).
* [x] Зареєструвати обидва сервіси у DI (`FinanceExtension`, `InventoryExtension`).
* [x] `ERP.API.csproj` уже має `ProjectReference` на `ERP.Modules.Finance` і `ERP.Modules.Inventory` — змін не потрібно.

---

## 🎮 Крок 2. Бекенд: ендпоінти експорту

> Реалізація: PDF-ендпоінт живиться від `IPdfInvoiceService` в `InvoicesController`
> (404 через локальний catch `KeyNotFoundException`, як в `UpdateInvoiceStatus`);
> експорт — у `StocksController` з `StockMovementExportFormats.TryParse` → 400
> `ValidationProblem` (українське повідомлення). Для SWAGGER-описів увімкнено
> `GenerateDocumentationFile` в `ERP.API.csproj` (CS1591 приглушено) та
> `IncludeXmlComments` у `SwaggerExtension`; додано XML-коментарі обох ендпоінтів.
> Побічно виправлено CS1574 у `ReadModelProjectionWorker` (не вистачало using
> `ERP.Modules.Analytics.Entities` для cref `ProjectionCheckpoint.LastError`).

* [x] У `FinanceController` (або новому `InvoicesController`) додати:
  * `GET /api/finance/invoices/{id}/pdf` — `[Authorize(Roles = "Admin,Manager")]`; повертає `File(pdfBytes, "application/pdf", $"invoice-{id}.pdf")`; 404 якщо інвойс не знайдено.
* [x] У `StocksController` додати:
  * `GET /api/stocks/movements/export?format=xlsx|csv&warehouseId=&type=&fromDate=&toDate=` — `[Authorize(Roles = "Admin,Manager,WarehouseWorker")]`;
  * для `xlsx` — `File(xlsxBytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "stock-movements.xlsx")`;
  * для `csv` — `File(csvBytes, "text/csv", "stock-movements.csv")`;
  * 400 якщо формат не підтримується.
* [x] Додати SWAGGER-опис для обох ендпоінтів.
* [x] Технічна примітка: великі файли генеруються в пам'яті; для великих обсягів можна додати потік (stream), але для Stage 27 достатньо `byte[]`.

---

## 🎨 Крок 3. Frontend: кнопки завантаження та файли

* [x] Фронтенд-сервіси:
  * `downloadInvoicePdf(id: number): Observable<Blob>` → `GET finance/invoices/{id}/pdf` (`FinanceService`);
  * `exportMovements(filters, format: 'xlsx' | 'csv'): Observable<Blob>` → `GET stocks/movements/export?...` (`MovementsService`).
* [x] `Finance` сторінка деталей інвойсу:
  * кнопка «Завантажити PDF накладну» біля інвойсу; при кліку — завантаження файлу через `URL.createObjectURL` і `<a download>` (спільна утиліта `saveBlob`).
* [x] `Movements` сторінка журналу рухів (`movements` / `stocks/movements`):
  * кнопки «Експорт у Excel» і «Експорт у CSV» біля фільтрів журналу;
  * кнопки відображаються завжди (порожній результат — файл лише із заголовками).
* [x] Українські лейбли: «Завантажити PDF накладну», «Експорт у Excel», «Експорт у CSV»; помилки — «Не вдалося завантажити PDF-накладну», «Не вдалося виконати експорт.».
* [x] Темна тема: кнопки використовують `UiButton` (`secondary`) з поточною палітрою.

> Реалізація (2026-12-17): експорт рухів жив у `features/movements/services/movements.ts`
> (журнал — у фічі `movements`, а не в `inventory`); новий метод `ApiService.download()`
> (`responseType: 'blob'`, та сама фільтрація query, що в `get`); `saveBlob` — спільна
> утиліта `shared/utils/download.ts` (якір додається в DOM і прибирається після кліку,
> `revokeObjectURL` — на наступному таску). Кнопка PDF з'являється лише після завантаження
> інвойсу; кнопки експорту відправляють поточні фільтри (бекенд ігнорує пагінацію).
> Темна тема кнопок (`UiButton secondary`) — перевірка в ручному E2E фінального блоку.

---

## 🧪 План тестів

### Backend
* [x] `InvoicePdfTests`:
  * `GET /api/finance/invoices/{id}/pdf` повертає `application/pdf` із непустим тілом для існуючого інвойсу;
  * 404 для неіснуючого інвойсу;
  * 403 для не-Admin/Manager.
* [x] `StockMovementsExportTests`:
  * `GET /api/stocks/movements/export?format=xlsx` повертає непустий xlsx з правильним content-type;
  * `GET /api/stocks/movements/export?format=csv` повертає непустий csv;
  * фільтри (склад, тип, дати) застосовуються до експорту як і до журнала;
  * 400 для невідомого формату;
  * ~~403 для не дозволеної ролі~~ — відносно цього ендпоінту не застосовно: усі три існуючі ролі (Admin/Manager/WarehouseWorker) мають читати рухи; замість цього перевірено 401 для анонімного запиту та 200 для WarehouseWorker.
* [x] Усі тести — в колекції `integration`, дельта-підхід, без абсолютних COUNT.

### Frontend
* [x] Спеки на сервіси експорту: правильні URL, методи, параметри формату (`movements.spec.ts` +2, новий `finance.spec.ts`).
* [x] Спеки на кнопки завантаження: клік ініціює завантаження файлу (мокнуті `URL.createObjectURL`/`revokeObjectURL` та клік якірa — `download.spec.ts`, `invoice-detail.spec.ts`, `movement-list.spec.ts`).
* [x] Існуючі finance/inventory спеки проходять без змін.
* [x] `ng test` (520/520, 64 файли), `ng build` — чисто; темна тема кнопок (`UiButton secondary`) — перевірка в ручному E2E фінального блоку.

---

## 📚 Документація та фінальна верифікація

* [x] Оновити `README.md`: Stage 27 — ендпоінти `finance/invoices/{id}/pdf` і `stocks/movements/export`, бібліотеки QuestPDF/EPPlus, формати xlsx/csv. (Також `README.ua.md` — паралельні розділи/рядки, як на Етапі 26.)
* [x] Оновити `ERP.API.http`: приклади `GET /api/finance/invoices/{id}/pdf`, `GET /api/stocks/movements/export?format=xlsx`. (Додано секцію «File generation (Stage 27)»: PDF, xlsx, csv і 400 на невідомий формат.)
* [x] Ручний E2E (2026-12-17 — пройдено):
  1. Створити замовлення → інвойс (Stage 19) → на сторінці інвойсу натиснути «Завантажити PDF накладну» → файл завантажується, відкривається, містить номер/суму/позиції;
  2. На сторінці журналів двигуннів натиснути «Експорт у Excel» → .xlsx завантажується і відкривається з правильними стовпцями;
  3. Натиснути «Експорт у CSV» → .csv завантажується;
  4. Перевірити фільтри експорту (за складом/датою) — у файлі лише відфільтровані рядки;
  5. Перевірити темну тему кнопок завантаження.

> Реалізація (2026-12-17): E2E виконано на редизайн-версії тулбара (коміти 27.12/27.13):
> кнопки експорту перенесено в заголовок сторінки (`UiButton primary` + SVG-іконки),
> «Скинути» — варіант `quiet` зі станом за `hasActiveFilters`, а верхній хедер показує
> хлібні крихти «Складський облік / Історія операцій» замість дубля заголовка сторінки.
> Темну тему перевірено в обох станах кнопок експорту та обох станах «Скинути».
* [x] `dotnet test`, `ng test`, `ng build` — зелені; зафіксувати фактичний baseline після Stage 26. (Backend **304/304** = 295 + 9 нових; frontend **520/520** = 508 + 12, 64 файли; `ng build` чистий. Після цих замірів змінювався лише docs-вміст, тож baseline лишається чинним.)

---

## 🚫 Поза межами Stage 27

* Генерування інших типів документів (договори, акти, накладні ТТН) — пізніші етапи.
* Розсилка файлів електронною поштою (потребує Stage 23 Outbox/поштовий провайдер).
* Електронний подпис документів, ПРРО/фіскалізація (інтеграції з Чекбокс/Вчасно.Каса — пізніші етапи).
* Потокове генерування великих файлів без завантаження в пам’ять (можна додати пізніше).
* Планувальник автоматичного експорту (щоденний/тижневий звіт) — безпосередньо користувач ініціює експорт.

---

## ✅ Критерії готовності

* [x] Додано бібліотеки PDF (QuestPDF або еквівалент) і Excel (EPPlus).
* [x] `GET /api/finance/invoices/{id}/pdf` генерує і віддає PDF-накладну; `GET /api/stocks/movements/export` — xlsx або csv із фільтрами.
* [x] Фронтенд має кнопки «Завантажити PDF накладну», «Експорт у Excel», «Експорт у CSV» з українськими лейблами.
* [x] Доступ до експорту відповідає ролям (Admin/Manager/WarehouseWorker).
* [x] Усі backend і frontend тести зелені; `dotnet test`, `ng test`, `ng build` проходять.
* [x] `README.md` і `ERP.API.http` оновлено.
