# 📋 План: Покращення CI/CD та моніторингу (Stage 29)

Цей етап додає Health Checks для API та бази даних, а також контейнери Prometheus і Grafana для моніторингу метрик .NET додатка та PostgreSQL.

> Джерело вимог: `Docs/Project upgrade plan_01.txt`, п. 4.3 «Покращення CI/CD та моніторингу»:
> * Додавання Health Checks для API та бази даних.
> * Налаштування контейнера з Prometheus та Grafana для моніторингу метрик .NET додатка та PostgreSQL.

> **Стан на старт (після Stage 28):** API працює на .NET 10, є `docker-compose.yml` лише з `erp_db` (PostgreSQL 17). Немає Health Checks, немає метрик, немає контейнерів Prometheus/Grafana, немає CI-конфігурації. Усі тексти UI — українською; існуючі сторінки консистентні у світлій і темній темах.

---

## 🧭 Ключові рішення етапу

* **Health Checks через вбудовані ASP.NET Core Health Checks.** Додати перевірку бази даних (Npgsql EF Core Health Check) і перевірку самого API. Ендпоінт `/health` — загальний статус; `/health/ready` — готовність до прийому запитів (база даних доступна); `/health/live` — живість процесу. Доступ для `Admin`/`Manager` (або anonymously за бажанням операційної команди; за замовчуванням обмежено роллю).
* **Метрики .NET через OpenTelemetry / Prometheus scraper.** Додати `OpenTelemetry` з `PrometheusExporter` для метрик .NET (запити, винятки, час відповіді, використання пам'яті/CPU) і `Npgsql`/OpenTelemetry для PostgreSQL. Ендпоінт `/metrics` у форматі Prometheus.
* **Docker-контейнери Prometheus і Grafana.** Розширити `docker-compose.yml` контейнерами `prometheus` і `grafana` з конфігурацією зібору метрик з `/metrics` і дашбордами за замовчуванням. Grafana підключається до Prometheus як джерела даних.
* **CI/CD конфігурація.** Додати GitHub Actions workflow (або аналог): `build` (збірка .NET і Angular), `test` (запуск `dotnet test` і `ng test`), `docker-build` (збірка образів API і фронтенду). Розгортання на/dev середовище — за бажанням команди.
* **Конфігурація через змінні середовища.** Рядки підключення, ключі API, паролі — через змінні середовища / User Secrets, а не захаркоджені.
* **Українські тексти, доступи.** Помилки Health Checks — українською; доступ до `/health` та `/metrics` обмежений роллю `Admin`/`Manager` (або IP-списком); Grafana — лише авторизовані користувачі.
* **Dark mode не стосується метрик** (Prometheus/Grafana — окремі інтерфейси), але сторінки API, що відображають статус, дотримуються поточної палітри.

---

## 🏗 Крок 1. Health Checks для API та бази даних

* [x] Додати пакети у `ERP.API.csproj`:
  * `Microsoft.Extensions.Diagnostics.HealthChecks` (уже входить в .NET SDK, але явне посилання якщо потрібно);
  * `AspNetCore.HealthChecks.SqlServer` — не потрібно, використовуємо `Npgsql` Health Check;
  * `Microsoft.Extensions.Diagnostics.HealthChecks.EntityFrameworkCore` для перевірки DbContext.
  <!-- Реалізація 2026-12-21: додано лише `Microsoft.Extensions.Diagnostics.HealthChecks.EntityFrameworkCore` 10.0.16 — базові `AddHealthChecks`/`MapHealthChecks` входять до Web SDK, окремий пакет не потрібен. -->
* [x] Створити розширення `HealthChecksExtension.ConfigureHealthChecks()` у `ERP.API/Extensions`:
  * `AddDbContextCheck<CoreDbContext>()` — перевірка з'єднання з базою даних;
  * `AddCheck("api", () => HealthCheckResult.Healthy("API works"))` — перевірка самого API;
  * опціонально перевірка `InventoryDbContext`, `SalesDbContext`, `AnalyticsDbContext` (якщо використовуються).
  <!-- Реалізація 2026-12-21: лише `CoreDbContext` (рішення: усі 8 контекстів ділять один connection string — один чек покриває сервер); чек БД має ім'я "db" (предикат готовності), опис «API працює» українською. Другий метод `MapHealthChecksEndpoints()` мапить три ендпоінти з `RequireRole("Admin","Manager")`. -->
* [x] Зареєструвати Health Checks у `Program.cs`:
  * `builder.Services.AddHealthChecks()`;
  * `app.MapHealthChecks("/health")` — загальний;
  * `app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = r => r.Name.Contains("db") })` — готовність (база даних);
  * `app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false })` — живість (процес працює).
  <!-- Реалізація 2026-12-21: `builder.ConfigureHealthChecks()` + `app.MapHealthChecksEndpoints()` (після `UseAuthorization`). Відповіді ендпоінтів — JSON (`status`/`entries` через власний `ResponseWriter`): framework-default у .NET 10 — plain text «Healthy» (перевірено на живому API), а details по чеках потрібні для діагностики. -->
* [x] Додати авторизацію для ендпоінтів Health Checks: `[Authorize(Roles = "Admin,Manager")]` або обмеження за IP (за бажанням). За замовчуванням — роль.
  <!-- Реалізація 2026-12-21 (рішення): Admin/Manager через endpoint-політику `RequireRole` на всіх трьох ендпоінтах; анонім → 401, WarehouseWorker → 403. -->
* [ ] Додати SWAGGER-опис для `/health/*` (опціонально).
  <!-- Пропущено (рішення 2026-12-21): Swashbuckle не показує minimal-API ендпоінти без додаткової інтеграції; JSON-відповідь health-чеків самодостатня. -->
* [x] Додати тест `HealthChecksTests`: `GET /health` повертає `HealthStatusHealthy`; `GET /health/ready` працює коли база доступна; анонім → 401/403 (залежно від конфігурації авторизації).
  <!-- Реалізація 2026-12-21: 4 тести — Admin/Manager → 200 Healthy (entries «api»+«db»), анонім → 401, WarehouseWorker → 403 на всіх трьох ендпоінтах. Сценарій «БД недоступна → Unhealthy» свідомо пропущено (рішення): токен для запиту неможливо здобути без живої БД (логін падає), анонім відсікається авторизацією до виконання чеків. -->

---

## 📊 Крок 2. Метрики .NET та Prometheus

* [x] Додати пакети у `ERP.API.csproj`:
  * `OpenTelemetry.Extensions.Hosting`;
  * `OpenTelemetry.Exporter.Prometheus.AspNetCore`;
  * `OpenTelemetry.Instrumentation.AspNetCore` (запити HTTP);
  * `OpenTelemetry.Instrumentation.Runtime` (Runtime метрики: CPU, пам'ять, GC);
  * опціонально `OpenTelemetry.Instrumentation.EntityFrameworkCore` (якщо доступно).
  <!-- Реалізація 2026-12-21 (рішення): замість OTel-стеку обрано `prometheus-net` + `prometheus-net.AspNetCore` 8.2.1 — стабільні й підтримувані; плановий `OpenTelemetry.Exporter.Prometheus.AspNetCore` не має жодного стабільного релізу (до 1.22.0-beta.1, upstream-підтримка припинена). Жоден OTel-пакет не додано: стандартні інтеграції Meters/EventCounter у prometheus-net уже покривають CPU/пам'ять/GC, а метрики EF Core та Npgsql приходять безкоштовно з .NET Meters. -->
* [x] Налаштувати OpenTelemetry у `Program.cs` / `appsettings.json`:
  * `builder.Services.AddOpenTelemetry().WithMetrics(metrics => metrics
    .AddAspNetCoreInstrumentation()
    .AddRuntimeInstrumentation()
    .AddPrometheusExporter());`
  <!-- Реалізація 2026-12-21: OTel-конфігурації немає (інший стек) — `app.UseHttpMetrics()` у Program.cs ПЕРЕД `ExceptionHandlingMiddleware` (мапер змінює код-відповіді, prometheus-net мусить бачити фінальні); runtime-метрики — через дефолтні інтеграції prometheus-net; жодної секції в appsettings.json не потрібно. -->
* [x] Ендпоінт `/metrics` у форматі Prometheus: `app.MapPrometheusScrapingEndpoint()`.
  <!-- Реалізація 2026-12-21: `app.MapMetrics()` (еквівалент із prometheus-net.AspNetCore); перевірено на живому API: 200, `text/plain; version=0.0.4`, HTTP-familys (`http_requests_received_total`, `http_requests_in_progress`, `http_request_duration_seconds`), runtime (`process_cpu_seconds_total`, `system_runtime_dotnet_gc_*`, пам'ять, thread pool), бонус — EF Core та Npgsql meters. -->
* [ ] Додати конфігурацію Prometheus у `docker-compose.yml` (скрінг `http://erp_api:8080/metrics` або аналогічно).
  <!-- Відкладено до Кроку 3 (рішення 2026-12-21): контейнера `erp_api` ще немає (з'явиться у Кроці 4), а `prometheus.yml` створюється саме в Кроці 3 — конфігурація зараз була б мертвою. -->
* [x] Додати тест `MetricsTests`: `GET /metrics` повертає `text/plain` з метриками (не порожнє тіло).
  <!-- Реалізація 2026-12-21: 1 тест — анонімний 200 + `text/plain` + не порожнє тіло + HTTP-families (тест спершу генерує запит, тож families певні незалежно від порядку тестів). Runtime-families не стверджуються в тесті (публікуються на своєму інтервалі — ризик флаку); наявність перевірено емпірично на живому API. -->
* [x] Перевірити, що `/metrics` обмежений роллю `Admin`/`Manager` (або за бажанням).
  <!-- Реалізація 2026-12-21 (рішення): АНОНІМНО — «або за бажанням» за планом; Prometheus не автентифікується (JWT короткочасний), а в метриках немає секретів. `/health` лишається під роллю (Крок 1). -->

---

## 🐳 Крок 3. Docker-контейнери Prometheus і Grafana

* [ ] Розширити `docker-compose.yml`:
  * `prometheus` — образ `prom/prometheus`, порт `9090`, конфігурація `prometheus.yml` зі скрінгом `erp_api` і `erp_db` (через `postgres_exporter` або безпосередньо);
  * `grafana` — образ `grafana/grafana`, порт `3000`, підключення до Prometheus як джерела даних, адмін-пароль через змінну середовища.
* [ ] Створити `prometheus/prometheus.yml` з джерелами метрик (API `/metrics`, PostgreSQL).
* [ ] Створити `grafana/provisioning/datasources/prometheus.yml` — автоматичне підключення Prometheus.
* [ ] Створити `grafana/provisioning/dashboards/` з дашбордами за замовчуванням:
  * HTTP запити (кількість, час відповіді, помилки);
  * Runtime метрики .NET (пам'ять, CPU, GC);
  * PostgreSQL підключення та розміри (якщо доступно).
* [ ] Оновити `.env` або змінні середовища для паролів Grafana/Prometheus.
* [ ] Додати інструкцію у `README.md` як запустити стек (`docker-compose up`) і отримати доступ до Grafana.

---

## 🔄 Крок 4. CI/CD конфігурація (GitHub Actions)

* [ ] Створити `.github/workflows/ci.yml`:
  * `build` — збірка `dotnet build` і `ng build`;
  * `test` — запуск `dotnet test` і `ng test`;
  * `docker-build` — збірка образу API (Dockerfile) і фронтенду (nginx або аналог);
  * виконувати на `push` та `pull_request` до `main`.
* [ ] Створити `Dockerfile` для `ERP.API` (базовий образ `mcr.microsoft.com/dotnet/aspnet:10.0`, збірка і публікація).
* [ ] Створити `Dockerfile` для фронтенду (nginx з зібраним `dist/`).
* [ ] Додати `docker-compose.ci.yml` або оновити головний `docker-compose.yml` для запуску API + фронтенду + БД у контейнерах.
* [ ] (Опціонально) workflow `cd.yml` для розгортання на dev/проміжне середовище після успішної збірки.
* [ ] Додати Secrets у GitHub репозиторії для паролів БД, API-ключів, паролю Grafana.

---

## 🧪 План тестів

### Backend
* [x] `HealthChecksTests`:
  * `GET /health` повертає `HealthStatusHealthy` (200);
  * `GET /health/ready` повертаєhealthy коли база доступна, unhealthy коли недоступна;
  * `GET /health/live` повертаєhealthy;
  * авторизація: анонім → 401/403 (якщо увімкнено), `Admin`/`Manager` → 200;
  * українські тексти помилок (якщо є кастомні повідомлення).
  <!-- Реалізація 2026-12-21: реалізовано всі пункти, крім «unhealthy коли недоступна» — його свідомо пропущено (рішення: спільний фікчстр не дає токен без живої БД, анонім → 401 на авторизації). Кастомних повідомлень про помилку немає; опис «api»-чеку українською («API працює»). -->
* [x] `MetricsTests`:
  * `GET /metrics` повертає `text/plain` з не порожнім тілом;
  * авторизація: анонім → 401/403; `Admin`/`Manager` → 200.
  <!-- Реалізація 2026-12-21: реалізовано контракт text/plain + не порожнє тіло + HTTP-families. Підрозділ «анонім → 401/403» ЗАПЕРЕЧЕНИЙ рішенням Кроку 2: /metrics анонімний (Prometheus не автентифікується) → анонім отримує 200; ролі нестосовні. Runtime-families свідомо не стверджуються в тесті (публікація на інтервалі — ризик флаку), наявність верифіковано на живому API. -->
* [ ] Усі тести — в колекції `integration`, дельта-підхід, без абсолютних COUNT.

### DevOps / Infrastructure
* [ ] `docker-compose.yml` валідний (`docker-compose config` проходить);
* `docker-compose up` піднімає `erp_db`, `erp_api`, `prometheus`, `grafana`;
* Health Check API відповідає всередині мережі Docker;
* Prometheus скрить метрики з API (перевірити через UI Prometheus або API `/api/v1/query`).
* [ ] GitHub Actions workflow проходить у форсі (push/PR) — збірка, тести, збірка образу.

### Frontend
* [ ] Не вимагає змін фронтенду (моніторинг — бекенд/інфраструктура).
* [ ] `ng test`, `ng build` — без змін (базовий залишається зеленим).

---

## 📚 Документація та фінальна верифікація

* [ ] Оновити `README.md`: Stages 1–29, Health Checks ендпоінти (`/health`, `/health/ready`, `/health/live`), метрики (`/metrics`), `docker-compose.yml` з Prometheus/Grafana, GitHub Actions CI/CD, інструкція запуску моніторингу.
* [ ] Оновити `ERP.API.http`: приклади `GET /health`, `GET /health/ready`, `GET /health/live`, `GET /metrics`.
* [ ] Додати `prometheus/prometheus.yml` і конфіги Grafana до репозиторію.
* [ ] Ручний E2E:
  1. Запустити `docker-compose up` → БД, API, Prometheus, Grafana піднімаються;
  2. Відкрити `http://localhost:5001/health` → статус healthy;
  3. Відкрити `http://localhost:9090` → Prometheus доступний, скрить метрики API;
  4. Відкрити `http://localhost:3000` → Grafana доступний, дашборди .NET/PostgreSQL відображаються;
  5. Запустити `dotnet test` і `ng test` — зелені;
  6. Запушити зміну у гілку → GitHub Actions workflow проходить.
* [ ] `dotnet test`, `ng test`, `ng build` — зелені; зафіксувати фактичний baseline після Stage 28.

---

## 🚫 Поза межами Stage 29

* Розгортання на продакшен (крім CI-збірки та опціонального CD workflow);
* Alerting/нотифікації (Alertmanager, email, Slack, Telegram) — можна додати пізніше;
* Логування в Elastic/ELK або Loki — лише метрики Prometheus/Grafana;
* Tracing (Jaeger/Tempo) — лише метрики, без розподілного трейсингу;
* Автоматичне масштабування (HPA/KEDA) — без оркестратора Kubernetes;
* Резервне копіювання БД (pg_dump) — можна додати окремо;
* Монетизація/платні тарифи моніторингу.

---

## ✅ Критерії готовності

* [ ] Health Checks `/health`, `/health/ready`, `/health/live` працюють, перевіряють API і базу даних;
* [ ] Ендпоінт `/metrics` повертає метрики .NET у форматі Prometheus;
* [ ] `docker-compose.yml` містить контейнери `erp_db`, `erp_api`, `prometheus`, `grafana`;
* [ ] Grafana підключений до Prometheus з дашбордами .NET/PostgreSQL за замовчуванням;
* [ ] GitHub Actions CI workflow (`build`, `test`, `docker-build`) створений і проходить;
* [ ] `Dockerfile` для API і фронтенду створений;
* [ ] Доступ до `/health` і `/metrics` обмежений роллю `Admin`/`Manager`;
* [ ] Усі backend і frontend тести зелені; `dotnet test`, `ng test`, `ng build` проходять;
* [ ] `README.md` і `ERP.API.http` оновлено.
