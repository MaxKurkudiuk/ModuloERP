# 📋 План: контейнеризація та повний локальний стек (Stage 35)

Кожен сервіс отримує власний Docker-образ, фронтенд — nginx-образ із runtime-конфігурацією, а `docker-compose.yml` піднімає **весь** стек однією командою: PostgreSQL з базами на сервіс, RabbitMQ, Core, Inventory, Sales, Finance, Analytics, Gateway, frontend і міграційні job-и. Це середовище стає еталоном для Kubernetes у Stage 36.

> **Стан на старт (після Stage 34):** усі бізнес-сервіси й gateway існують як окремі .NET-проєкти, кожен зі своєю БД і конфігурацією через `appsettings.json`/User Secrets. Фронтенд має **захардкоджений** `baseUrl = 'https://localhost:7001/api'` в `erp-frontend/src/app/core/services/api.service.ts`. `docker-compose.yml` містить лише `erp_db` (і RabbitMQ зі Stage 30). Dockerfile-ів немає.

---

## 🧭 Ключові рішення етапу

* **Один образ = один сервіс.** `ERP.Services.Core`, `.Inventory`, `.Sales`, `.Finance`, `.Analytics`, `ERP.Gateway` — окремі Dockerfile-и; спільного «мегаобразу» немає.
* **Multi-stage + chiseled runtime.** Збірка на `mcr.microsoft.com/dotnet/sdk:10.0`, запуск на `mcr.microsoft.com/dotnet/aspnet:10.0` (за можливості — `-noble-chiseled`), non-root користувач `app`, `readOnlyRootFilesystem` у K8s.
* **Міграції — окремий крок.** Ані `ERP.API`, ані сервіси не викликають `Database.Migrate()` на старті у production; для цього є `ERP.Migrator` (або EF bundle на сервіс), який запускається одноразово з блокуванням.
* **Runtime-конфігурація фронтенду.** `ApiService` переходить на `window.__ERP_CONFIG__?.apiBaseUrl ?? '/api'`; nginx віддає `/config.js`, який у K8s монтується з ConfigMap. Один образ — кілька середовищ.
* **Compose-профілі.** `infra`, `app`, `observability` — можна підняти лише БД/брокер для локальної розробки або весь стек.
* **Секрети — через env.** `.env` (не в git) + `.env.example`; у K8s — Secret/External Secrets. Жодних паролів у `docker-compose.yml` чи образах.
* **Healthchecks і порядок старту.** `depends_on: condition: service_healthy`; сервіси мають `/health/live` і `/health/ready`.
* **Українські тексти, світла тема.** UI не змінюється, крім конфігурації API-адреси; дизайн-система за `AGENTS.md` зберігається.

---

## 🐳 Крок 1. Спільні налаштування збірки

* [ ] Додати `Directory.Build.props` (усі проєкти: `Nullable=enable`, `ImplicitUsings=enable`, `TreatWarningsAsErrors` для нових сервісів, `InvariantGlobalization=true` за потреби).
* [ ] Додати `Directory.Packages.props` (Central Package Management): зафіксувати версії EF Core 10, Npgsql, MassTransit, YARP, OpenTelemetry, Polly тощо.
* [ ] Додати `.dockerignore` (`.git`, `bin`, `obj`, `node_modules`, `dist`, `**/*.user`, `Docs`).
* [ ] Перевірити, що `dotnet publish -c Release` кожного сервісу проходить без попереджень.

---

## 📦 Крок 2. Dockerfile для .NET-сервісів

Шаблон (повторити для кожного сервісу зі своїм `.csproj`):

```dockerfile
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props Directory.Packages.props ModuloERP.slnx ./
COPY ERP.Contracts/ ERP.Contracts/
COPY ERP.Messaging/ ERP.Messaging/
COPY ERP.Core/ ERP.Core/                 # лише якщо сервіс його використовує
COPY ERP.Modules.Inventory/ ERP.Modules.Inventory/
COPY ERP.Services.Inventory/ ERP.Services.Inventory/
RUN dotnet restore ERP.Services.Inventory/ERP.Services.Inventory.csproj
RUN dotnet publish ERP.Services.Inventory/ERP.Services.Inventory.csproj \
    -c Release -o /app --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080 \
    DOTNET_RUNNING_IN_CONTAINER=true
# curl потрібен лише для HEALTHCHECK; у chiseled-образі використовуйте probes Kubernetes
RUN apt-get update && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*
COPY --from=build --chown=app:app /app .
USER app
EXPOSE 8080
HEALTHCHECK --interval=15s --timeout=3s --start-period=20s --retries=5 \
  CMD curl -fsS http://localhost:8080/health/live || exit 1
ENTRYPOINT ["dotnet", "ERP.Services.Inventory.dll"]
```

* [ ] Створити `Dockerfile` для `ERP.Services.Core`, `ERP.Services.Inventory`, `ERP.Services.Sales`, `ERP.Services.Finance`, `ERP.Services.Analytics`, `ERP.Gateway`.
* [ ] Для healthcheck у chiseled-образі або додати `curl`, або використовувати окремий `HEALTHCHECK`-скрипт на основі `dotnet`/`wget`; у K8s healthcheck виконують probes, тому в образі він опційний.
* [ ] Перевірити розмір образів і час збірки; шари `restore`/`publish` мають кешуватися.

---

## 🖥 Крок 3. Frontend-образ і runtime-конфігурація

* [ ] `erp-frontend/Dockerfile`:
  ```dockerfile
  FROM node:24-alpine AS build
  WORKDIR /app
  COPY package*.json ./
  RUN npm ci
  COPY . .
  RUN npm run build -- --configuration production

  FROM nginx:1.27-alpine
  COPY nginx.conf /etc/nginx/conf.d/default.conf
  COPY --from=build /app/dist/erp-frontend/browser /usr/share/nginx/html
  EXPOSE 80
  ```
* [ ] `erp-frontend/nginx.conf`: SPA fallback (`try_files $uri $uri/ /index.html`), `gzip on`, security headers (`X-Content-Type-Options`, `X-Frame-Options`, `Referrer-Policy`), кеш `index.html` — `no-store`, assets — immutable.
* [ ] Змінити `ApiService`:
  ```ts
  private readonly baseUrl = (window as any).__ERP_CONFIG__?.apiBaseUrl ?? '/api';
  ```
* [ ] Додати `erp-frontend/public/config.js`:
  ```js
  window.__ERP_CONFIG__ = { apiBaseUrl: '/api' };
  ```
* [ ] У K8s `config.js` монтується з ConfigMap (Stage 36); у compose — через volume або `envsubst`-entrypoint.
* [ ] Оновити `index.html`, щоб підключав `config.js` перед `main.js`.
* [ ] Перевірити, що relative `/api` працює через nginx-proxy на gateway (без CORS у production).

---

## 🧱 Крок 4. PostgreSQL з базами на сервіс

* [ ] Додати `docker/postgres/init/01-databases.sql`:
  ```sql
  CREATE DATABASE erp_core;
  CREATE DATABASE erp_inventory;
  CREATE DATABASE erp_sales;
  CREATE DATABASE erp_finance;
  CREATE DATABASE erp_analytics;
  ```
* [ ] Монтувати init-скрипт у `/docker-entrypoint-initdb.d` (виконується лише при першому створенні volume).
* [ ] Оновити `docker-compose.yml`: healthcheck `pg_isready`, `volumes: pgdata`.
* [ ] Задокументувати, що зміна init-скрипта вимагає `docker compose down -v` (або ручного створення БД).
* [ ] Перенести локальні рядки підключення у `.env` (`POSTGRES_PASSWORD`, `ERP_DB_HOST` тощо).

---

## 🧩 Крок 5. Повний `docker-compose.yml`

* [ ] Описати сервіси:

| Сервіс | Образ/контекст | Порт (host:container) | Залежності |
|---|---|---|---|
| `erp_db` | `postgres:17-alpine` | `5432:5432` | — |
| `rabbitmq` | `rabbitmq:4-management-alpine` | `5672`, `15672` | — |
| `erp_core` | `ERP.Services.Core` | `5501:8080` | db, rabbitmq |
| `erp_inventory` | `ERP.Services.Inventory` | `5101:8080` | db, rabbitmq |
| `erp_sales` | `ERP.Services.Sales` | `5201:8080` | db, rabbitmq |
| `erp_finance` | `ERP.Services.Finance` | `5301:8080` | db, rabbitmq |
| `erp_analytics` | `ERP.Services.Analytics` | `5401:8080` | db, rabbitmq |
| `erp_gateway` | `ERP.Gateway` | `7001:8080`, `5001:8080` | усі сервіси |
| `erp_frontend` | `erp-frontend` | `8080:80` | gateway |
| `erp_migrator` | `ERP.Migrator` (one-shot) | — | db |
| `prometheus`, `grafana`, `jaeger` | профіль `observability` | `9090`, `3000`, `16686` | — |

* [ ] Environment для сервісів:
  ```yaml
  erp_sales:
    environment:
      ASPNETCORE_ENVIRONMENT: Development
      ConnectionStrings__Sales: Host=erp_db;Port=5432;Database=erp_sales;Username=erp_admin;Password=${POSTGRES_PASSWORD}
      RabbitMq__Host: rabbitmq
      RabbitMq__Username: erp
      RabbitMq__Password: ${RABBITMQ_PASSWORD}
      Jwt__Secret: ${JWT_SECRET}
    depends_on:
      erp_db: { condition: service_healthy }
      rabbitmq: { condition: service_healthy }
      erp_migrator: { condition: service_completed_successfully }
  ```
* [ ] Профілі: `infra` (db + rabbitmq), `app` (сервіси + gateway + frontend), `observability`.
* [ ] Healthchecks на `/health/live`; `restart: unless-stopped`; ліміти пам'яті (опційно).
* [ ] Мережа `erp_net` (bridge); gateway — єдина точка входу для фронтенду.

---

## 🗃 Крок 6. Міграції як окремий крок

* [ ] Створити `ERP.Migrator` (консольний проєкт) або EF bundles:
  ```bash
  dotnet ef migrations bundle --context SalesDbContext \
    --project ERP.Modules.Sales --startup-project ERP.Services.Sales \
    -o migrate-sales
  ```
* [ ] `ERP.Migrator` послідовно застосовує міграції всіх контекстів; використовує `pg_advisory_lock` (наприклад, `hashtext('erp_migrations')`), щоб паралельні репліки не конфліктували.
* [ ] Поведінка: retry з backoff, доки БД не готова; exit code `0` при успіху, `1` при помилці з українським повідомленням у логах.
* [ ] У compose — `erp_migrator` з `restart: "no"` і `depends_on: service_completed_successfully` у сервісів.
* [ ] У CI додати крок `docker compose run --rm erp_migrator` після підйому БД.

---

## 🔐 Крок 7. Конфігурація та секрети

* [ ] Додати `.env.example`:
  ```dotenv
  POSTGRES_PASSWORD=change_me
  RABBITMQ_PASSWORD=change_me
  JWT_SECRET=change_me_min_32_chars
  GRAFANA_ADMIN_PASSWORD=change_me
  ```
* [ ] Оновити `.gitignore`: `.env`, `*.local`, сертифікати.
* [ ] Задокументувати пріоритет: User Secrets (локально поза Docker) → env (Docker) → K8s Secret/ConfigMap.
* [ ] Перевірити, що жоден образ не містить `.env`/секретів (`docker history`, `trivy image`).

---

## 🧪 Крок 8. Smoke-тести та CI

* [ ] `scripts/smoke.ps1`:
  1. `docker compose up -d --build` → дочекатися healthy;
  2. логін `admin` → токен;
  3. створити склад + залишок → створити замовлення → перевірити інвойс → оплатити;
  4. `GET /api/analytics/summary` → KPI > 0;
  5. `POST /api/finance/rates/refresh` двічі → один рядок;
  6. перевірити фронтенд `http://localhost:8080` (200 + `config.js`).
* [ ] Додати `docker compose config` і `docker compose up --wait` у CI (Stage 29 workflow).
* [ ] Кешувати Docker-шари в CI (`buildx`, `cache-from/to=gha`).
* [ ] Тест «холодний старт»: видалити volume, підняти стек, міграції застосувались, smoke зелений.

---

## 📚 Документація та фінальна верифікація

* [ ] Оновити `README.md`: архітектурна схема compose, таблиця портів, `.env`, команди `docker compose --profile ... up`, міграції, smoke.
* [ ] Оновити `ERP.API.http`: базовий URL `http://localhost:7001/api` (gateway).
* [ ] ADR `Docs/ADR/0011-containerization.md`: базові образи, runtime-конфіг фронтенду, міграційна стратегія.
* [ ] Оновити `ARCHITECTURE.md`: секція «Deployment and CI» — production-compose топологія (сервіси, gateway, мігратор, профілі), runtime-конфіг фронтенду, стратегія міграцій.
* [ ] Ручний E2E: підняти стек з нуля, пройти smoke, перезапустити окремий сервіс — стек лишається працездатним.
* [ ] `dotnet build`, `dotnet test`, `ng build`, `ng test` — зелені.

---

## 🚫 Поза межами Stage 35

* Kubernetes-маніфести/Helm — Stage 36.
* Service mesh, mTLS — Stage 37.
* Production-секрети (Vault/External Secrets) — Stage 36–37.
* Оптимізація розмірів образів до мінімуму (distroless native AOT) — за потреби пізніше.
* Мультиархітектурні збірки (arm64) — опційно.

---

## ✅ Критерії готовності

* [ ] Кожен сервіс має Dockerfile; `docker compose build` проходить.
* [ ] `docker compose up` з нуля піднімає БД, RabbitMQ, мігратор, усі сервіси, gateway і фронтенд.
* [ ] Міграції застосовуються одноразовим job-ом з блокуванням; сервіси не мігрують БД самостійно.
* [ ] Фронтенд використовує runtime `config.js`; жодних захардкоджених хостів.
* [ ] Секрети — лише через env/Secrets; `.env.example` документований.
* [ ] Smoke-скрипт проходить на чистому volume; CI збирає образи.
* [ ] Healthchecks і порядок старту працюють; перезапуск сервісу не ламає стек.
