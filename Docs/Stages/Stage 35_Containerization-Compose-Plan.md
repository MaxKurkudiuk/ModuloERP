# 📋 План: контейнеризація та повний локальний стек (Stage 35)

Stage 29 уже дав базову контейнеризацію (`ERP.API` + `erp_frontend` + `erp_db` + RabbitMQ + Prometheus/Grafana), а Stage 31–34 виносять бізнес-контексти в `ERP.Gateway`, `ERP.Services.Core`, `.Inventory`, `.Sales`, `.Finance`, `.Analytics` з власними БД. Stage 35 доводить це до повного локального стеку: окремий образ на кожен процес, runtime-конфіг фронтенду, ініціалізація п'яти сервісних БД, одноразовий `ERP.Migrator`, healthchecks/порядок старту, оновлений `docker-compose.yml`, smoke і CI. Це середовище стає еталоном для Kubernetes у Stage 36.

> **Стан на старт (обов'язкова передумова — Stage 31, 32, 33 і 34 завершені).** `ERP.Gateway` (YARP) маршрутизує `/api/*` і `/api/v1/*`, має JWT/CORS/rate-limit/correlation-id, `/health/live|ready`, `/metrics` і rollback-прапорці. Працюють окремі сервіси: `ERP.Services.Core` (`erp_core`), `ERP.Services.Inventory` (`erp_inventory`, порт `5101`), `ERP.Services.Sales` (`erp_sales`, `5201`, сага), `ERP.Services.Finance` (`erp_finance`, `5301`), `ERP.Services.Analytics` (`erp_analytics`, `5401`); кожен має власний outbox/консьюмери й не реєструє чужі `DbContext`. Моноліт `ERP.API` на перехідний період працює за gateway (host `5100`) і обслуговує решту маршрутів (CRM/Delivery/Purchasing тощо); п'ять винесених контекстів дивляться в сервісні БД для rollback. Host dev: gateway `https://localhost:7001;http://localhost:5001`, моноліт `5100`, сервіси `5101/5201/5301/5401/5501`. Фронтенд і далі читає `window.__ERP_API_URL__`; Stage 34 не змінював `erp-frontend/`.
>
> **Фактичний стан коду на 2026-12-22 (перевірено; на гілці Stage 31 виконано лише Крок 1, Stage 32–34 і Кроки 2–6 Stage 31 ще не реалізовано):**
> * **Проєкти/порти:** `ERP.Gateway`, `ERP.Services.*`, `ERP.Migrator`, `ERP.ArchitectureTests`, `Directory.Build.props`, `Directory.Packages.props` у solution **ще немає**; є `ERP.API` (`launchSettings.json`: `http://localhost:5001`, `https://localhost:7001`) та `ERP.Modules.*`/`ERP.Core`/`ERP.Contracts`/`ERP.Messaging`. Версії NuGet пінуються в кожному `.csproj` (у `ERP.Messaging.csproj` прямо зафіксовано, що `Directory.Packages.props` немає); глобального CPM немає.
> * **Docker/Compose зараз (Stage 29/30):** кореневий `Dockerfile` (SDK 10 → aspnet 10) збирає лише `ERP.API`, restore-`COPY` містить 11 наявних csproj (`ERP.Core`, `ERP.Contracts`, `ERP.Messaging`, `ERP.API`, 7 модулів), `EXPOSE 8080`, процес працює від root (немає `USER app`). `erp-frontend/Dockerfile` — `node:22-alpine` + `nginx:1.30-alpine`, `npm ci` + `npx ng build`, entrypoint `docker-entrypoint.d/10-erp-api-config.sh`. Сервісних Dockerfile-ів, `erp_migrator`, `docker/postgres/init`, compose-профілів немає.
> * **Frontend runtime-конфіг:** `erp-frontend/public/config.js` задає `window.__ERP_API_URL__ = 'https://localhost:7001/api'`; `erp-frontend/src/app/core/services/api.service.ts` читає `globalThis.__ERP_API_URL__` із тим самим fallback; `erp-frontend/src/index.html` уже підключає `<script src="config.js"></script>` перед бандлом. `10-erp-api-config.sh` переписує `config.js` з `ERP_API_URL` (обрізає кінцевий `/`). `erp-frontend/nginx.conf` проксує `/api/` на `erp_api:8080` через resolver `127.0.0.11`, має SPA-fallback і `Cache-Control: no-store` для `/config.js` і `/index.html`; gzip/security headers ще немає.
> * **`docker-compose.yml`:** сервіси `erp_db` (`postgres:17-alpine`, контейнер `erp_postgres_db`, `POSTGRES_USER=erp_admin`, пароль `erp_secure_password123` зашитий у compose, `POSTGRES_DB=modulo_erp_db`, `127.0.0.1:5432:5432`, healthcheck `pg_isready`, volume `pgdata`), `rabbitmq` (контейнер `erp_rabbitmq`, `rabbitmq:4-management-alpine`, `127.0.0.1:5672`/`15672`, `RABBITMQ_PASSWORD`-fallback `erp_dev_password`, volume `rabbitmqdata`), `erp_api` (build `.`, `127.0.0.1:5010:8080`, `ConnectionStrings__DefaultConnection` → `modulo_erp_db`, `DatabaseSettings__Password`, `JwtSettings__Secret`, `RabbitMq__Host: erp_rabbitmq`, `Messaging__Mode: "Dual"`, залежить від `erp_db` healthy), `erp_frontend` (`127.0.0.1:4300:80`, `ERP_API_URL: "/api"`, залежить від `erp_api`), `prometheus` (`prom/prometheus:v3.17.0`, `127.0.0.1:9090:9090`), `grafana` (`grafana/grafana:13.4.0`, `127.0.0.1:3000:3000`), `postgres_exporter` (внутрішній, DSN на `modulo_erp_db`). Volumes: `pgdata`, `promdata`, `grafanadata`, `rabbitmqdata`. Ініціалізації сервісних БД, мігратора, gateway і сервісів у compose немає.
> * **Health/metrics:** `ERP.API` має `/health`, `/health/ready` (`CoreDbContext` + RabbitMQ, якщо bus увімкнено), `/health/live` — усі три через `RequireAuthorization` лише `Admin,Manager`; `/metrics` через `MapMetrics()` скрейпиться Prometheus без токена. `prometheus/prometheus.yml` скрейпить `erp_api:8080` і `postgres_exporter:9187`. `Program.cs` не викликає `Database.Migrate()`; міграції застосовуються вручну (або `TestFixture` на Testcontainers у порядку Core → Inventory → CRM → Sales → Delivery → Finance → Purchasing → Analytics).
> * **Конфіг/секрети/CI:** `ERP.API/appsettings.json` має порожні `JwtSettings:Secret` і `RabbitMq:Password`, `Messaging:Mode=InProcess`/`OutboxEnabled=false`, `RabbitMq:Enabled=true`, `RabbitMq:Username=erp`, `Analytics:ProjectionMode=Background`; `DatabaseSettings:Password` передається окремо (User Secrets/env) і без нього `ConfigureDbContext` кидає виняток. `.env.example` містить `JWT_SECRET`, `GRAFANA_ADMIN_PASSWORD`, `RABBITMQ_PASSWORD` (без `POSTGRES_PASSWORD`); `.env` уже в `.gitignore`, `.dockerignore` (корінь і `erp-frontend/`) уже існують. CI `.github/workflows/ci.yml` має `build` (dotnet build + Node 22 `ng build`), `test` (`ERP.IntegrationTests` + `ng test --watch=false`) і `docker-build` (збирає лише кореневий API-образ і frontend-образ; компоуз-конфіг/smoke не перевіряються).
> * **Відома залежність Sales-міграцій:** міграція `20261122083632_ReplaceCustomerInfoWithCrm` у `SalesDbContext` кидає виняток, якщо в тій самій БД немає `crm."Customers"` (`to_regclass('crm."Customers"') IS NULL`). Дані з `modulo_erp_db` переносяться разом із `__EFMigrationsHistory`, але **чиста** `erp_sales` без CRM-схеми не пройде цю міграцію з нуля; Stage 33/Stage 35 мають це врахувати до холодного старту.

---

## 🧭 Ключові рішення етапу

* **Один образ = один процес.** Наявний кореневий `Dockerfile` лишається образом моноліту `ERP.API`; для `ERP.Gateway`, `ERP.Services.Core/.Inventory/.Sales/.Finance/.Analytics` і `ERP.Migrator` — окремі Dockerfile-и (build context — корінь репозиторію, бо є проєктні посилання). «Мегаобразу» немає. `erp-frontend` — окремий nginx-образ.
* **Базові образи без зміни платформи.** Multi-stage `mcr.microsoft.com/dotnet/sdk:10.0` → `mcr.microsoft.com/dotnet/aspnet:10.0` (як у наявному `Dockerfile`), без обов'язкового chiseled у Stage 35; non-root (`USER app`/`$APP_UID`) для нових і наявного API-образу. Chiseled/distroless/native AOT — лише опційно пізніше; якщо chiseled, Docker `HEALTHCHECK` замінюється на оркестраторні probes.
* **Runtime-конфіг фронтенду зберігає наявний контракт.** `window.__ERP_API_URL__` + `public/config.js` + entrypoint `10-erp-api-config.sh` з `ERP_API_URL` — це вже реалізовано в Stage 29; перехід на вигаданий `__ERP_CONFIG__`/`apiBaseUrl` **не робиться**. У compose `ERP_API_URL=/api`; nginx проксує `/api/` на `erp_gateway:8080` замість `erp_api:8080`; host dev і далі використовує fallback `https://localhost:7001/api` (тепер це gateway).
* **БД на сервіс, ініціалізація — idempotent SQL.** `erp_db` створює п'ять сервісних БД (`erp_core`, `erp_inventory`, `erp_sales`, `erp_finance`, `erp_analytics`) через `docker/postgres/init/01-databases.sql`; `modulo_erp_db` лишається default-БД і до Stage 38 тримає монолітні CRM/Delivery/Purchasing та read-only архів старих схем. Init-скрипти виконуються лише на порожньому `pgdata`; для наявного dev-тому — задокументована ручна команда. Схеми всередині сервісних БД ті самі (`core`, `inventory`, `sales`, `finance`, `analytics`), cross-database FK немає.
* **Міграції — окремий одноразовий `ERP.Migrator`.** Ні `ERP.API`, ні сервіси не викликають `Database.Migrate()` на старті. `ERP.Migrator` застосовує міграції до кожної цільової БД, бере **per-database** `pg_advisory_lock` (advisory lock у PostgreSQL діє в межах однієї БД), робить retry/backoff, повертає exit code `0`/`1`; у compose це сервіс із `restart: "no"`, від якого залежать застосунки через `service_completed_successfully`.
* **Compose зберігає звичку `docker compose up -d` = повний стек.** Наявні сервіси/контейнери/loopback-порти не перейменовуються без потреби; monitoring лишається в default-стеку, тому сервіси **не** ховаються за профілями. «Інфра-онлі» — явними іменами (`docker compose up -d erp_db rabbitmq`), а профілі — лише для додаткових опційних інструментів, якщо з'являться.
* **Єдиний вхід API в compose — gateway.** `erp_gateway` публікується на `127.0.0.1:5010:8080` (HTTP; замінює `erp_api:5010` зі Stage 29), `erp_api` стає внутрішнім `erp_api:8080`; п'ять сервісів публікуються loopback `5101/5201/5301/5401/5501` для dev-дебагу. Host dev gateway лишається `https://localhost:7001;http://localhost:5001`; HTTPS у compose не вдаємо (TLS-термінація — frontend/K8s Ingress).
* **Healthchecks сумісні з наявною авторизацією.** `ERP.API` `/health*` лишаються `Admin/Manager`-захищеними (Stage 29/32), тому compose/Docker healthcheck моноліту не викликає їх анонімно. Нові сервіси й gateway віддають внутрішні анонімні `/health/live` (liveness) і `/health/ready` (БД + RabbitMQ) на контейнерному порту (назовні gateway закритий loopback), як очікуватиме Kubernetes у Stage 36; `/metrics` кожного сервісу скрейпиться Prometheus.
* **Секрети — через env/`.env`/User Secrets.** У compose лишаються deliberate dev-fallback-и (як зараз), але пароль БД виноситься в `POSTGRES_PASSWORD` (`.env.example`, не в git); жоден образ не містить `.env`. Пріоритет: User Secrets (host dev) → env (Docker/CI) → K8s Secret/ConfigMap (Stage 36).
* **D5 Phase 2 і cutover — не Stage 35.** Stage 35 не перемикає дефолт `Messaging:Mode`, не видаляє legacy-хендлери й не повторює міграцію даних Stage 32–34. Він лише узгоджує compose-конфіг із результатом Stage 33 (якщо D5 відкладено — лишається наявний `Dual` для моноліту; сервіси мають власні outbox/`Broker`/`Dual` за своїми планами).
* **Українські тексти, світла тема.** UI не змінюється; зміни в `erp-frontend/` — лише `nginx.conf` (проксі на gateway, gzip/security headers/cache) і, за потреби, коментарі до наявного runtime-конфігу; дизайн-система та Vitest-спеки зберігаються.

---

## 📋 Передумови Stage 35 (Stage 31–34)

* [ ] **Stage 31 завершено:** Кроки 2–6 закрили прямі міжмодульні залежності, є `ERP.ArchitectureTests`, `/api/v1`-аліаси, `Docs/Architecture/Api-Route-Ownership.md`; `OrderCreatedEvent`/legacy-хендлери не заважають контейнерному запуску (D5 Phase 2 — за Stage 33).
* [ ] **Stage 32 завершено:** `ERP.Gateway` і `ERP.Services.Inventory` існують, Inventory на `erp_inventory`, gateway-маршрути/rollback-прапорці працюють; у `Dockerfile` restore-`COPY` вже включає `ERP.Gateway.csproj` і `ERP.Services.Inventory.csproj`; можливі мінімальні Dockerfile-и/сервіс у compose зі Stage 32 готові до доопрацювання тут.
* [ ] **Stage 33 завершено:** `ERP.Services.Sales` на `erp_sales`, `Prometheus` уже скрейпить gateway/Sales `/metrics`; **вирішено питання `ReplaceCustomerInfoWithCrm` для чистої `erp_sales`** (адаптована міграція/безпечний baseline для порожньої сервісної БД без CRM-backfill: на чистих `erp_sales` вона не повинна кидати «crm schema is missing», а на `modulo_erp_db` історія міграцій не змінюється). Рішення D5 Phase 2 (виконано/відкладено) зафіксовано.
* [ ] **Stage 34 завершено:** `ERP.Services.Core/.Finance/.Analytics` на `erp_core`/`erp_finance`/`erp_analytics`, gateway-маршрути й `/api/v1`-аліаси для них працюють; `CoreDbContext`/`FinanceDbContext`/`AnalyticsDbContext` моноліту на перехідний період налаштовані на сервісні БД (для rollback); `/api/finance/*`, `/api/fiscal/*`, `/api/analytics/*`, `/api/auth/*`, `/api/profile/*`, `/api/items/*`, `/api/users/*`, `/api/core/*` ведуть через gateway; `ConnectionStrings:Core|Inventory|Sales|Finance|Analytics` визначені в сервісах/моноліті згідно з планами Stage 32–34.
* [ ] Перевірити, що `dotnet build ModuloERP.slnx`, `dotnet test ERP.IntegrationTests`, `npx ng test --watch=false` і `npx ng build` зелені **до** початку контейнерних змін; `ERP.API` не запущений на Windows, коли збираються тести (блокування DLL).

---

## 🧱 Крок 1. Спільні налаштування збірки та `.dockerignore`

* [ ] **Не вводити Central Package Management у Stage 35.** `Directory.Packages.props`/CPM відхилено свідомо: усі `.csproj` уже пінують версії (EF Core `10.0.16`, Npgsql `10.0.3`, MassTransit `8.5.13`, MediatR `14.2.0`, YARP — у Stage 32 тощо), а коментар у `ERP.Messaging.csproj` фіксує відсутність `Directory.Packages.props`; масова міграція версій не входить у Stage 35. Якщо нові сервіси Stage 32–34 створили власні `.csproj`, вони мають ті самі `TargetFramework=net10.0`, `Nullable=enable`, `ImplicitUsings=enable` і піновані версії (не нижчі за наявні патчі CVE).
* [ ] `Directory.Build.props` **не обов'язковий**; додавати його лише якщо він прибирає реальне дублювання без зміни поведінки наявних проєктів/тестів (не ламати `GenerateDocumentationFile`/`NoWarn` у `ERP.API` та `UserSecretsId`). За замовчуванням — не додавати.
* [ ] Перевірити та за потреби розширити наявні `.dockerignore`:
  * корінь уже ігнорує `.env`, `.git`, `.gitnexus`, `.opencode`, `.vs`, `.idea`, `**/bin`, `**/obj`, `Docs`, `erp-frontend`, `scripts`, `TestResults`, `*.md`, `*.user`; додати `.github`, `deploy` (коли з'явиться), `*.local`, за потреби `.env.*` (але не виключати `appsettings*.json`); нові каталоги `ERP.Gateway/`, `ERP.Services.*/`, `ERP.Migrator/` мають потрапляти в build context для restore/publish;
  * `erp-frontend/.dockerignore` уже ігнорує `node_modules`, `dist`, `.angular`, `coverage`, `.env`, `*.md`; перевірити, що `docker-entrypoint.d/`, `nginx.conf`, `public/config.js` не випадково виключені.
* [ ] Кореневий `Dockerfile` (образ моноліту): додати в restore-`COPY`-список усі нові csproj зі Stage 32–34 (`ERP.Gateway.csproj`, `ERP.Services.Core/.Inventory/.Sales/.Finance/.Analytics.csproj`, `ERP.Migrator.csproj` — якщо `ERP.Migrator` не потрібен для `ERP.API`, все одно список має бути повним для консистентності/нових сервісів) і перевірити, що `dotnet publish -c Release` моноліту та кожного нового host-проєкту проходить.
* [ ] Зафіксувати, що всі образи збираються з кореня репозиторію (`docker build -f <проєкт>/Dockerfile .`), тому шляхи проєктних посилань у restore/publish-шарах однакові; `.dockerignore` не має відкидати `ERP.Contracts`/`ERP.Core`/`ERP.Messaging`/`ERP.Modules.*`.

---

## 🐳 Крок 2. Dockerfile для сервісів, gateway і мігратора

Шаблон для нових .NET-процесів (повторити для кожного зі своїм `.csproj`/dll; `ERP.API` — наявний кореневий `Dockerfile`, який допрацьовується, а не дублюється):

```dockerfile
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
# Restore-шар: спершу всі csproj у тій самій структурі, що в репозиторії,
# як це вже зроблено в кореневому Dockerfile для ERP.API.
COPY ERP.Core/ERP.Core.csproj ERP.Core/
COPY ERP.Contracts/ERP.Contracts.csproj ERP.Contracts/
COPY ERP.Messaging/ERP.Messaging.csproj ERP.Messaging/
COPY ERP.Modules.Inventory/ERP.Modules.Inventory.csproj ERP.Modules.Inventory/
COPY ERP.Services.Inventory/ERP.Services.Inventory.csproj ERP.Services.Inventory/
# ... решта потрібних csproj (усі проєктні посилання сервісу) ...
RUN dotnet restore ERP.Services.Inventory/ERP.Services.Inventory.csproj

COPY . .
RUN dotnet publish ERP.Services.Inventory/ERP.Services.Inventory.csproj \
    -c Release -o /app/publish --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080 \
    DOTNET_RUNNING_IN_CONTAINER=true
# curl потрібен лише для Docker HEALTHCHECK у Stage 35; у chiseled-варіанті
# healthcheck виконують probes оркестратора.
RUN apt-get update && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*
COPY --from=build --chown=app:app /app/publish .
USER app
EXPOSE 8080
HEALTHCHECK --interval=15s --timeout=3s --start-period=20s --retries=5 \
  CMD curl -fsS http://localhost:8080/health/live || exit 1
ENTRYPOINT ["dotnet", "ERP.Services.Inventory.dll"]
```

* [ ] Створити/доопрацювати Dockerfile-и (якщо Stage 32–34 створили мінімальні — привести до єдиного шаблону): `ERP.Gateway/Dockerfile`, `ERP.Services.Core/Dockerfile`, `ERP.Services.Inventory/Dockerfile`, `ERP.Services.Sales/Dockerfile`, `ERP.Services.Finance/Dockerfile`, `ERP.Services.Analytics/Dockerfile`, `ERP.Migrator/Dockerfile`.
* [ ] Наявний кореневий `Dockerfile` для `ERP.API`: додати non-root (`COPY --chown=app:app` + `USER app`; перевірити, що застосунок не пише в `/app`), зберегти `EXPOSE 8080`/`ENTRYPOINT ["dotnet", "ERP.API.dll"]`; **не** додавати анонімний HTTP healthcheck на `/health/live` (ендпоінт лишається `Admin/Manager`-захищеним; для compose використовувати TCP/внутрішню перевірку або не покладатися на healthcheck моноліту до Stage 38). За потреби встановити `curl` у runtime-шар лише для не-role-gated перевірок, але це не обов'язково для моноліту.
* [ ] Усі нові сервіси та `ERP.Gateway` мають віддавати анонімні `/health/live` і `/health/ready` на внутрішньому `:8080` (ready перевіряє власну БД і RabbitMQ; gateway — доступність кластерів через внутрішній liveness/TCP, не через role-gated `/health/*` моноліту); `/metrics` доступний Prometheus; `ERP.Migrator` не має HTTP-порту й healthcheck не потребує.
* [ ] Перевірити розмір образів і кешування шарів (restore окремо від publish; `COPY . .` після restore); `dotnet publish` кожного host-проєкту проходить без помилок. Обов'язкові `USER app` для .NET-образів; `readOnlyRootFilesystem`/`capabilities.drop` — уже вимога Kubernetes Stage 36 (перевірити сумісність, що сервіси не пишуть у корінь ФС, окрім `/tmp`/логування в stdout).

---

## 🖥 Крок 3. Frontend-образ, nginx і runtime-конфігурація

* [ ] Зберегти наявний `erp-frontend/Dockerfile` (`node:22-alpine` → `nginx:1.30-alpine`, `npm ci` + `npx ng build`, `docker-entrypoint.d/` зі скриптом `10-erp-api-config.sh`) і runtime-контракт `ERP_API_URL` → `/usr/share/nginx/html/config.js` (`window.__ERP_API_URL__ = '...';`). Не міняти `ApiService` на `__ERP_CONFIG__`/`apiBaseUrl`; `index.html` уже підключає `config.js` перед бандлом.
* [ ] Оновити `erp-frontend/nginx.conf`:
  * перевести `/api/`-проксі з `http://erp_api:8080` на `http://erp_gateway:8080` (зберегти `resolver 127.0.0.11 valid=30s` і variable-`proxy_pass`, щоб перестворення контейнера gateway не ламало проксі); оновити комментарі;
  * додати `gzip on`/`gzip_types` (text/css, application/javascript, application/json, image/svg+xml тощо), базові security headers (`X-Content-Type-Options: nosniff`, `X-Frame-Options: SAMEORIGIN`, `Referrer-Policy: strict-origin-when-cross-origin`) без CSP, який зламав би наявний inline theme-script у `index.html`;
  * зберегти `try_files $uri $uri/ /index.html` і `Cache-Control: no-store` для `/config.js` та `/index.html`; для хешованих бандлів/асетів додати довгий immutable-cache (`/assets/` або `*.js`/`*.css` з хешем у імені); перевірити, що `/config.js` і `/index.html` не кешуються після перезбірки образу;
  * переконатися, що проксі передає `Authorization`, `X-Correlation-Id` і не додає CORS (same-origin через nginx: браузер ходить на `http://localhost:4300/api`, CORS не задіяний).
* [ ] Compose: `erp_frontend` лишається `127.0.0.1:4300:80`, `ERP_API_URL: "/api"`; `depends_on` gateway; healthcheck (за наявності `wget` у `nginx:alpine`) на `/` або `/config.js`; не публікувати nginx на `0.0.0.0`.
* [ ] Перевірити, що `public/config.js` з дефолтом `https://localhost:7001/api` лишається для host-dev/`ng serve`/спеків, а в контейнері entrypoint перезаписує його на `/api` (без подвійного слеша); `ng test --watch=false` для `api.service.spec` та `ng build` зелені; змін UI немає.

---

## 🧱 Крок 4. PostgreSQL: бази на сервіс та init-скрипт

* [ ] Додати `docker/postgres/init/01-databases.sql` з idempotent створенням п'яти сервісних БД (виконується `psql` у контейнері postgres; `\gexec` коректно працює в init-скриптах):
  ```sql
  SELECT 'CREATE DATABASE erp_core'
  WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = 'erp_core')\gexec
  SELECT 'CREATE DATABASE erp_inventory'
  WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = 'erp_inventory')\gexec
  SELECT 'CREATE DATABASE erp_sales'
  WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = 'erp_sales')\gexec
  SELECT 'CREATE DATABASE erp_finance'
  WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = 'erp_finance')\gexec
  SELECT 'CREATE DATABASE erp_analytics'
  WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = 'erp_analytics')\gexec
  ```
* [ ] У `erp_db` змонтувати `./docker/postgres/init:/docker-entrypoint-initdb.d:ro`; зберегти `POSTGRES_USER=erp_admin`, `POSTGRES_DB=modulo_erp_db`, loopback `127.0.0.1:5432:5432`, healthcheck `pg_isready -U erp_admin -d modulo_erp_db`, volume `pgdata`. Пароль `POSTGRES_PASSWORD` винести через `${POSTGRES_PASSWORD:-erp_secure_password123}` (див. Крок 7).
* [ ] Задокументувати (README/`README.ua.md`), що init-скрипти виконуються лише на **порожньому** `pgdata`: для наявного dev-тому створити БД вручну тим самим SQL через `docker exec erp_postgres_db psql -U erp_admin -d postgres -f -` (або додати `scripts/create-service-databases.sql` для повторного запуску); після цього — `ERP.Migrator`. Для чистої перевірки — `docker compose down -v` (попередження: видаляє `pgdata`/`rabbitmqdata`/`promdata`/`grafanadata`).
* [ ] Підтвердити, що `modulo_erp_db` лишається default-БД моноліту для CRM/Delivery/Purchasing і read-only архіву старих схем до Stage 38; сервісні БД не містять таблиць чужих контекстів; cross-database FK немає; іменування таблиць/схем у сервісних БД збережене (`core."Users"`, `inventory."Stocks"`, `sales."Orders"`, `finance."Invoices"`, `analytics."OrderReadModels"` тощо).

---

## 🧩 Крок 5. Повний `docker-compose.yml`

Зберегти наявні service key/container name/volumes/loopback-конвенції й додати заплановані сервіси (позначено **наявне** / **planned**):

| Сервіс (service key) | Образ / build | Порт (host:container) | Залежності / примітка |
|---|---|---|---|
| `erp_db` (**наявне**) | `postgres:17-alpine`, контейнер `erp_postgres_db` | `127.0.0.1:5432:5432` | healthcheck `pg_isready`; том `pgdata`; + init-скрипт (Крок 4) |
| `rabbitmq` (**наявне**) | `rabbitmq:4-management-alpine`, контейнер `erp_rabbitmq` | `127.0.0.1:5672:5672`, `127.0.0.1:15672:15672` | healthcheck `rabbitmq-diagnostics -q ping`; том `rabbitmqdata`; `RABBITMQ_PASSWORD`-fallback |
| `erp_migrator` (**planned**) | build `ERP.Migrator/Dockerfile` | — | `restart: "no"`; `depends_on: erp_db (service_healthy)`; застосовує всі міграції до цільових БД і завершується з кодом 0 |
| `erp_core` (**planned**) | build `ERP.Services.Core/Dockerfile` | `127.0.0.1:5501:8080` | `depends_on`: db healthy, rabbitmq healthy, migrator `service_completed_successfully`; БД `erp_core` |
| `erp_inventory` (**planned**) | build `ERP.Services.Inventory/Dockerfile` | `127.0.0.1:5101:8080` | те саме; БД `erp_inventory` |
| `erp_sales` (**planned**) | build `ERP.Services.Sales/Dockerfile` | `127.0.0.1:5201:8080` | те саме; БД `erp_sales`; сага/консьюмери |
| `erp_finance` (**planned**) | build `ERP.Services.Finance/Dockerfile` | `127.0.0.1:5301:8080` | те саме; БД `erp_finance` |
| `erp_analytics` (**planned**) | build `ERP.Services.Analytics/Dockerfile` | `127.0.0.1:5401:8080` | те саме; БД `erp_analytics` |
| `erp_api` (**наявне, змінене**) | build `.` (`Dockerfile`) | внутрішній `erp_api:8080` (host-публікації немає; host dev лишається `5100`) | `depends_on`: db healthy, rabbitmq healthy, migrator `service_completed_successfully`; `ConnectionStrings__DefaultConnection` → `modulo_erp_db`, а `ConnectionStrings__Core|Inventory|Sales|Finance|Analytics` — на відповідні сервісні БД (перехідний rollback зі Stage 32–34); `Messaging__Mode` за рішенням Stage 33 (наявний baseline — `Dual`, D5 тут не виконується) |
| `erp_gateway` (**planned**) | build `ERP.Gateway/Dockerfile` | `127.0.0.1:5010:8080` (HTTP-вхід API; замінює старий `erp_api:5010`; host dev — `7001/5001`) | `depends_on` сервіси healthy; env `ReverseProxy__Clusters__*__Destinations__d1__Address` на `http://erp_*:8080/` та `http://erp_api:8080/`; `JwtSettings__Secret` той самий; `/health/live|ready` і `/metrics` |
| `erp_frontend` (**наявне, змінене**) | build `erp-frontend/Dockerfile` | `127.0.0.1:4300:80` | `depends_on: erp_gateway`; `ERP_API_URL: "/api"`; nginx проксує `/api/` на `erp_gateway:8080` |
| `prometheus` (**наявне**) | `prom/prometheus:v3.17.0` | `127.0.0.1:9090:9090` | scrape gateway/сервісів/monolith/postgres (Крок 8); том `promdata` |
| `grafana` (**наявне**) | `grafana/grafana:13.4.0` | `127.0.0.1:3000:3000` | `GF_USERS_ALLOW_SIGN_UP=false`; provisioning + `grafanadata` |
| `postgres_exporter` (**наявне**) | `prometheuscommunity/postgres-exporter:v0.21.1` | — (internal) | DSN на `erp_db`/`modulo_erp_db` з `${POSTGRES_PASSWORD:-...}` |

* [ ] Приклад environment для сервісу (ключі — **фактичні** назви конфігурації, не вигадані `Jwt__Secret`/`RabbitMq__User`):
  ```yaml
  erp_sales:
    environment:
      ASPNETCORE_ENVIRONMENT: Development
      ConnectionStrings__Sales: "Host=erp_db;Port=5432;Database=erp_sales;Username=erp_admin;Password="
      DatabaseSettings__Password: ${POSTGRES_PASSWORD:-erp_secure_password123}
      JwtSettings__Secret: ${JWT_SECRET:-dev_only_jwt_secret_change_me_0123456789abcdef}
      RabbitMq__Host: rabbitmq
      RabbitMq__Password: ${RABBITMQ_PASSWORD:-erp_dev_password}
      RabbitMq__ServiceName: erp-sales
      Messaging__Mode: Broker   # за планом Stage 33/34; якщо D5 відкладено, узгодити з рішенням Stage 33
    depends_on:
      erp_db: { condition: service_healthy }
      rabbitmq: { condition: service_healthy }
      erp_migrator: { condition: service_completed_successfully }
  ```
  Для решти сервісів — аналогічно зі своїм `ConnectionStrings__<Context>` (`Core`, `Inventory`, `Finance`, `Analytics`), своїм `RabbitMq__ServiceName` (`erp-core`, `erp-inventory`, `erp-finance`, `erp-analytics`) і тим самим `DatabaseSettings__Password`/`JwtSettings__Secret`/`RabbitMq__Password`. Наявний `erp_api` зберігає `RabbitMq__Host: erp_rabbitmq` або переходить на canonical service name `rabbitmq` (обидва резолвляться в compose-мережі; узгодити однаково для всіх); `Username` для RabbitMQ — `erp` (як у `appsettings.json`/`rabbitmq`), за потреби явно `RabbitMq__Username: erp`.
* [ ] `erp_migrator` env: ті самі `ConnectionStrings__Core|Inventory|Sales|Finance|Analytics` + `ConnectionStrings__DefaultConnection` (`modulo_erp_db` для CRM/Delivery/Purchasing) + `DatabaseSettings__Password`; жодного `JwtSettings`/RabbitMQ не потрібно; `restart: "no"`.
* [ ] Healthchecks/порядок старту: `erp_db`/`rabbitmq` healthy; `erp_migrator` completed successfully; сервіси — healthy (власні анонімні `/health/live|ready`); `erp_gateway` — healthy після старту сервісів (або стартує й віддає 502, поки сервіси піднімаються, — обрати один варіант і зафіксувати; readiness gateway перевіряє кластери); `erp_frontend` залежить від gateway; `prometheus`/`grafana` — як зараз. `restart: unless-stopped` для long-running сервісів; `erp_migrator` не перезапускати як daemon.
* [ ] Мережа: або лишити default compose-мережу (як зараз), або додати явну `erp_net` (bridge) і підключити всі сервіси — головне, щоб імена `erp_db`, `rabbitmq`, `erp_gateway`, `erp_*` резолвились; не публікувати порти на `0.0.0.0`. Явні `container_name` для нових контейнерів (`erp_gateway`, `erp_core`, …) — за бажанням, DNS іде за service key; наявні container_name не змінювати без потреби.
* [ ] Профілі: **не** переносити наявні `erp_db`/`rabbitmq`/monitoring під `profiles`, щоб `docker compose up -d` і далі піднімав повний стек (обіцянка Stage 29/README). Для інфра-онлі використовувати `docker compose up -d erp_db rabbitmq`; опційні профілі (наприклад, для додаткових dev-інструментів) — лише як окремі нові сервіси, не змінюючи default-поведінку. Jaeger/OpenTelemetry-стек не додавати (його немає в наявному compose; observability — Stage 37).

---

## 🗃 Крок 6. `ERP.Migrator`: міграції як окремий крок

* [ ] Створити консольний проєкт `ERP.Migrator` (`net10.0`) у `ModuloERP.slnx` (без web-host), посилання на `ERP.Core` і `ERP.Modules.*` (контексти), за потреби `ERP.Contracts`/`ERP.Messaging` для спільних опцій; окремий `appsettings.json` з шаблонами рядків підключення (без паролів), пароль — через `DatabaseSettings:Password`/env. Додати `ERP.Migrator.csproj` до restore-`COPY`-списку кореневого `Dockerfile` і створити `ERP.Migrator/Dockerfile` (Крок 2).
* [ ] Мапа контекст → БД (конфігурація через env/User Secrets):
  * `CoreDbContext` → `ConnectionStrings:Core` (`erp_core`);
  * `InventoryDbContext` → `ConnectionStrings:Inventory` (`erp_inventory`);
  * `SalesDbContext` → `ConnectionStrings:Sales` (`erp_sales`);
  * `FinanceDbContext` → `ConnectionStrings:Finance` (`erp_finance`);
  * `AnalyticsDbContext` → `ConnectionStrings:Analytics` (`erp_analytics`);
  * `CrmDbContext`, `DeliveryDbContext`, `PurchasingDbContext` → `ConnectionStrings:DefaultConnection` (`modulo_erp_db`, поки моноліт їх обслуговує до Stage 38).
  Для кожного рядка застосувати `NpgsqlConnectionStringBuilder { Password = DatabaseSettings:Password }` (як `DbContextExtension`), перевіряти наявність пароля на старті й завершуватися з понятним повідомленням, якщо конфіг відсутній.
* [ ] Порядок/поведінка: для кожної цільової БД окремо відкрити з'єднання, взяти **per-database** `pg_advisory_lock(hashtext('erp_migrations'))` (або інший стабільний ключ), застосувати міграції всіх контекстів цієї БД (`Database.MigrateAsync`) і зняти lock; retry з backoff, поки БД не приймає з'єднання (наприклад, 5 спроб із зростаючою паузою; compose `depends_on service_healthy` — додатковий захист); exit code `0` при успіху, `1` при будь-якій помилці з логом (українською/зрозумілим оператору текстом + деталі винятку). Повторний запуск на вже мігрованих БД — no-op (усі міграції в `__EFMigrationsHistory`).
* [ ] **Обов'язково закрити Sales-caveat:** до cold-start перевірки Stage 33 має зробити `erp_sales` мігрованою з нуля (або адаптувати `ReplaceCustomerInfoWithCrm`, щоб на порожній БД без `crm."Customers"`/legacy-замовлень CRM-backfill був no-op, або надати окремий baseline для сервісної БД); інакше `ERP.Migrator` на чистій `erp_sales` впаде. На `modulo_erp_db` історія міграцій не переписується; у `erp_sales` CRM-схеми немає й не буде (cross-DB FK заборонено). Перевірити, що на `modulo_erp_db` мігратор не запускає повторно Core/Inventory/Sales/Finance/Analytics (лише CRM/Delivery/Purchasing) і не чіпає archive-схеми.
* [ ] У compose — `erp_migrator` з `restart: "no"` і залежність сервісів/`erp_api` від `service_completed_successfully`; команда ручного запуску `docker compose run --rm erp_migrator` (після зміни міграцій) задокументована. У CI — крок перевірки мігратора на чистій БД (через compose-smoke або окремий job).
* [ ] Не додавати `Database.Migrate()`/`EnsureCreated()` у `Program.cs` сервісів чи `ERP.API`; production-поведінка — тільки мігратор.

---

## 🔐 Крок 7. Конфігурація та секрети

* [ ] Оновити `.env.example` (наявні `JWT_SECRET`, `GRAFANA_ADMIN_PASSWORD`, `RABBITMQ_PASSWORD` зберегти) і додати `POSTGRES_PASSWORD` з dev-дефолтом `erp_secure_password123`, синхронізованим із `${POSTGRES_PASSWORD:-...}` у `erp_db`, `DatabaseSettings__Password` усіх .NET-сервісів/мігратора та DSN `postgres_exporter`:
  ```dotenv
  POSTGRES_PASSWORD=erp_secure_password123
  RABBITMQ_PASSWORD=erp_dev_password
  JWT_SECRET=dev_only_jwt_secret_change_me_0123456789abcdef
  GRAFANA_ADMIN_PASSWORD=erp_grafana_dev
  ```
  Якщо пароль БД міститиме спецсимволи URL, у DSN `postgres_exporter` їх треба URL-encode або використати окремі `DATA_SOURCE_URI`/`DATA_SOURCE_USER`/`DATA_SOURCE_PASS`; зафіксувати це в README.
* [ ] `.gitignore` уже ігнорує `.env`; `.dockerignore` уже виключає `.env` з build context. Додатково перевірити, що `.env`/`*.local`/сертифікати не потрапляють в образи (`docker history`, огляд шарів; `trivy image` — за наявності в CI).
* [ ] Задокументувати пріоритет: User Secrets (локальний запуск поза Docker, як у README) → environment variables (compose/`.env`, CI) → K8s Secret/ConfigMap (Stage 36). Нагадати, що `appsettings.json` навмисно лишає `JwtSettings:Secret` і `RabbitMq:Password` порожніми, а `DatabaseSettings:Password` без значення валить старт; у compose/CI dev-fallback-и є явними non-secrets.
* [ ] Перевірити, що env-ключі не переплутані: `JwtSettings__Secret` (не `Jwt__Secret`), `DatabaseSettings__Password`, `RabbitMq__Host`/`RabbitMq__Password`/`RabbitMq__ServiceName`/`RabbitMq__Username`, `ConnectionStrings__<Context>`, `Messaging__Mode`, `ERP_API_URL`, `ReverseProxy__Clusters__*__Destinations__d1__Address`; `ASPNETCORE_ENVIRONMENT=Development` у dev-compose, не в production-образах.

---

## 🧪 Крок 8. Smoke, моніторинг і CI

* [ ] Оновити `prometheus/prometheus.yml`: зберегти job `postgres` (`postgres_exporter:9187`); додати/оновити scrape-цілі `erp_gateway:8080`, `erp_core:8080`, `erp_inventory:8080`, `erp_sales:8080`, `erp_finance:8080`, `erp_analytics:8080` (`/metrics`, labels `app`); `erp_api:8080` лишити, доки моноліт існує (до Stage 38). Перевірити, що Grafana provisioning `grafana/provisioning/dashboards/erp-monitoring.json` не ламається й показує метрики нових target-ів (за потреби оновити запити/підписи в межах наявного дашборду).
* [ ] Додати `scripts/smoke.ps1` (PowerShell, як наявні скрипти в `scripts/`), який працює проти compose-стеку (`-BaseUrl http://localhost:5010` для gateway або `http://localhost:4300/api` для same-origin через nginx):
  1. дочекатися healthy-сервісів (`docker compose ps`/health), перевірити, що `erp_migrator` завершився з кодом 0;
  2. зареєструвати адміна через `POST /api/auth/register` (числова роль `0`), активувати `PendingApproval` у `erp_core` (`UPDATE core."Users" SET "Status"='Active' WHERE "Email"=...` — той самий підхід, що в `scripts/seed-test-users.ps1`), залогінитися `POST /api/auth/login` і отримати JWT;
  3. створити товар (`POST /api/items`), склад (`POST /api/warehouses`), залишок (`POST /api/stocks/adjust`); створити замовлення (`POST /api/orders`) і врахувати можливий `201`/`202` саги Stage 33 (дочекатися `GET /api/orders/{id}` / за потреби `POST /api/finance/invoices/sync`), перевірити рух складу й рівно один інвойс (`GET /api/finance/invoices`); оплатити інвойс `PATCH /api/finance/invoices/{id}/status` → `Paid`, перевірити `PaymentStatus`/відповідь; дочекатися проєкції й перевірити `GET /api/analytics/summary` (KPI/лічильники > 0);
  4. перевірити фронтенд: `GET http://localhost:4300/` → 200, `GET http://localhost:4300/config.js` містить `window.__ERP_API_URL__ = '/api'` (без захардкодженого `localhost`), `GET http://localhost:4300/api/items` з токеном проходить через nginx → gateway; gateway `GET /health/live` → 200;
  5. **не викликати реальні зовнішні API**: жодного `POST /api/finance/rates/refresh` (це пішло б у реальний `bank.gov.ua`; у compose немає NBU-стаба), жодних реальних carrier/ПРРО-запитів; фіскальні/курсові/перевізні сценарії тестуються наявними стабами в інтеграційних тестах (`FiscalApiStubServer`, `e2e-stub-server.mjs`), а не в compose-smoke. Якщо сценарій оплати/оновлення статусу може зачепити фіскалізацію — не переводити замовлення в `Paid` через `OrderStatus` у smoke або налаштувати `Fiscal`/`Delivery` base URL на стаб із `scripts/e2e-stub-server.mjs` (окремий сервіс/хост, поза обов'язковим обсягом).
* [ ] Оновити `.github/workflows/ci.yml`:
  * наявні `build`/`test` не ламати (Node 22, `dotnet build ModuloERP.slnx`, `dotnet test ERP.IntegrationTests`, `ng test --watch=false`, `ng build`);
  * `docker-build`: збирати **всі** образи (кореневий `ERP.API`, `erp-frontend`, `ERP.Gateway`, п'ять `ERP.Services.*`, `ERP.Migrator`), а не лише `moduloerp-api:ci`/`moduloerp-frontend:ci`; додати `docker compose config --quiet`; за можливості кешувати шари (`buildx`, `cache-from/to=gha`);
  * додати job `compose-smoke`: `docker compose up -d --build --wait` (або wait-цикл) + `scripts/smoke.ps1` на чистому стеку; без секретів — використовуються dev-fallback-и; за потреби `docker compose down -v` після job;
  * перевірити cold start і повторний запуск мігратора (другий `docker compose run --rm erp_migrator` — exit 0/no-op).
* [ ] Тест «холодний старт»: `docker compose down -v` → `docker compose up -d --build` → усі п'ять БД створені init-скриптом, `erp_migrator` успішний (включно з чистою `erp_sales`), сервіси healthy, smoke зелений. Окремо перевірити оновлення наявного dev-тому: ручне створення БД + `dotnet ef`/`erp_migrator` для вже наявних даних.

---

## 🧪 План тестів

* [ ] **Збірка/конфігурація compose:** `docker compose config --quiet` без помилок; `docker compose build` усіх образів; перевірка, що `erp_db`/`rabbitmq`/`erp_migrator`/сервіси/gateway/frontend/monitoring у default-профілі, а `docker compose up -d erp_db rabbitmq` піднімає лише інфраструктуру; loopback-порти не слухають `0.0.0.0`.
* [ ] **Образ/безпека:** .NET-образи працюють від non-root (`USER app`); `.env`/секрети відсутні в build context та шарах (`docker history`); healthcheck нових сервісів/gateway відповідає на анонімний `/health/live`; `/health/live` моноліту без токена повертає 401 (не зламано).
* [ ] **Мігратор:** на чистих БД застосовує всі контексти в правильні БД; повторний запуск — no-op; конкурентний запуск двох міграторів на одну БД серіалізується advisory-lock-ом без помилок; відсутній пароль/БД → exit code 1 зі зрозумілим логом; retry працює при пізньому старті `erp_db`; `erp_sales` з нуля проходить (після Stage 33 fix); `modulo_erp_db` отримує лише CRM/Delivery/Purchasing, старі сервісні схеми не змінюються; `Program.cs` застосунків не викликає `Database.Migrate()`.
* [ ] **Frontend runtime/nginx:** `config.js` переписується з `ERP_API_URL=/api` (trailing slash обрізається), без `ERP_API_URL` лишається dev-дефолт; `/api/` проксі йде на `erp_gateway:8080`; `/config.js` та `/index.html` мають `no-store`; gzip/security headers присутні; SPA-fallback працює; `ApiService`/існуючі Vitest-спеки (`window.__ERP_API_URL__`) зелені; `ng build` чистий.
* [ ] **PostgreSQL init:** на порожньому `pgdata` створюються `erp_core`, `erp_inventory`, `erp_sales`, `erp_finance`, `erp_analytics` (idempotent SQL, повторне виконання не падає); на наявному томі init не запускається, ручна команда створення БД задокументована й перевірена; `modulo_erp_db` лишається доступною.
* [ ] **Healthchecks/порядок/стійкість:** сервіси стартують лише після здорового `erp_db`/`rabbitmq` і успішного `erp_migrator`; `erp_frontend` доступний на `http://localhost:4300`, gateway — на `http://localhost:5010`; перезапуск окремого сервісу (`docker compose restart erp_sales`) не ламає стек і не перезапускає мігратор; недоступний сервіс дає 502 `ProblemDetails` від gateway (як у Stage 32–34), а не сирий стек.
* [ ] **Smoke/CI:** `scripts/smoke.ps1` зелений на чистому volume і після повторного `docker compose up -d`; smoke не звертається до реальних NBU/carrier/ПРРО; CI `build`/`test`/`docker-build`/`compose-smoke` зелені; холодний старт перевірено.
* [ ] **Регресія:** `dotnet test ERP.IntegrationTests` (усі набори, включно з `HealthChecksTests`/`MetricsTests` і архітектурними тестами), `npx ng test --watch=false`, `npx ng build` — зелені; змін у публічних API/маршрутах/UI немає.

---

## 📚 Документація та фінальна верифікація

* [ ] Оновити `README.md` + `README.ua.md`: актуальна топологія compose (наявні Stage 29 сервіси + gateway/п'ять сервісів/migrator), таблиця портів (`4300` frontend, `5010` gateway у compose, `7001/5001` gateway host dev, `5100` моноліт host dev, `5101/5201/5301/5401/5501` сервіси loopback, `5432`/`5672`/`15672`/`9090`/`3000`), `.env`/`.env.example` (`POSTGRES_PASSWORD` та інші), `docker compose up -d` (повний стек) vs `docker compose up -d erp_db rabbitmq` (інфра), ініціалізація БД на новому/наявному томі, `ERP.Migrator`/`docker compose run --rm erp_migrator`, smoke і CI, `ERP_API_URL=/api` та `window.__ERP_API_URL__`, попередження про dev-fallback-и.
* [ ] Оновити `ERP.API.http`: базовий URL gateway (`http://localhost:5010/api` у compose або `https://localhost:7001/api` у host dev), приклади health/metrics gateway/сервісів, без реальних NBU/ПРРО/carrier-запитів.
* [ ] ADR `Docs/ADR/0011-containerization.md` (нумерація після Stage 31–34 ADR 0002–0010; `0012-kubernetes-platform.md` — Stage 36): стратегія «один образ = один процес», базові образи/non-root, runtime-конфіг фронтенду `__ERP_API_URL__`, DB-per-service init, `ERP.Migrator`/per-database advisory lock/retry, default compose-стек і місце профілів, healthchecks і сумісність із role-gated `/health*` моноліту.
* [ ] Оновити `ARCHITECTURE.md`: секція «Deployment and CI» — compose-топологія (gateway, сервіси, мігратор, моноліт на перехідний період, monitoring), порти/мережі, runtime-конфіг фронтенду, стратегія міграцій, CI jobs. Оновити `Docs/STATE.md` через `docs-keeper` (Stage 35 статус, наступний Stage 36).
* [ ] Ревʼю-субагенти за `AGENTS.md`: `devops` (Dockerfile-и, `docker-compose.yml`, nginx, CI, `scripts/smoke.ps1`, новий проєкт `ERP.Migrator` у solution/restore COPY), `security` (секрети/`.env`/loopback-порти/анонімні health-ендпоінти/доступ до `/metrics`), `db-migrations` (init SQL, `ERP.Migrator`, per-database lock, Sales CRM-caveat, порядок міграцій), `frontend` (зміни в `erp-frontend/nginx.conf`/конфіг), `review` (загальний); за потреби `architect` (межі `ERP.Migrator`/реєстрації/конфіг сервісів). Зауваження закрити до підготовки комітів.
* [ ] Фінальна перевірка: `dotnet build ModuloERP.slnx`, `dotnet test ERP.IntegrationTests`, `npx ng test --watch=false`, `npx ng build`, `docker compose config --quiet`, `docker compose build`, холодний старт + `scripts/smoke.ps1` — зелені; ручний E2E: підняти стек з нуля, пройти smoke, перезапустити окремий сервіс — стек лишається працездатним. Host API зупинити перед `dotnet test` на Windows (блокування DLL).

---

## 🚫 Поза межами Stage 35

* Kubernetes-маніфести/Helm/Ingress/TLS/автомасштабування — Stage 36.
* Service mesh, mTLS, ротація JWT-ключів/JWKS — Stage 36–37.
* Production-секрети (Vault/External Secrets) — Stage 36–37.
* Видалення моноліту/`ERP.API`/старих схем і перенесення CRM/Delivery/Purchasing — Stage 38; повторний D5 Phase 2 — не Stage 35.
* Зміни бізнес-логіки, нові API/ендпоінти, зміни UI або дизайн-системи; перехід на `__ERP_CONFIG__`/`apiBaseUrl` (наявний `__ERP_API_URL__` зберігається).
* Реальні NBU/ПРРО/платіжні/carrier API в тестах чи smoke — лише наявні стаби.
* Повна оптимізація розмірів образів (chiseled/AOT/distroless), мультиархітектурні збірки (arm64) — опційно пізніше; додаткові observability-інструменти (Jaeger/OpenTelemetry-стек) — Stage 37.

---

## ✅ Критерії готовності

* [ ] Кожен процес (`ERP.API`, `ERP.Gateway`, `ERP.Services.Core/.Inventory/.Sales/.Finance/.Analytics`, `ERP.Migrator`, `erp-frontend`) має Dockerfile; `docker compose build` проходить; .NET-образи працюють non-root; кореневий `Dockerfile` містить усі нові csproj у restore-`COPY`-списку.
* [ ] `docker compose up -d` з нуля піднімає `erp_db` (з п'ятьма сервісними БД), `rabbitmq`, `erp_migrator`, п'ять сервісів, `erp_api`, `erp_gateway`, `erp_frontend` і наявний monitoring; сервіси healthy, порядок старту через `depends_on`/healthchecks працює; `docker compose up -d erp_db rabbitmq` піднімає лише інфраструктуру; default-поведінка compose не зламана профілями.
* [ ] Міграції застосовуються одноразовим `ERP.Migrator` із per-database `pg_advisory_lock`, retry та exit-code-ами; сервіси/моноліт не мігрують БД самостійно; повторний запуск — no-op; чиста `erp_sales` мігрується без CRM-помилки; `modulo_erp_db` лишається для CRM/Delivery/Purchasing і архіву.
* [ ] Фронтенд використовує наявний runtime-конфіг `config.js`/`window.__ERP_API_URL__` (`ERP_API_URL=/api` у compose), nginx проксує `/api/` на `erp_gateway:8080`, має SPA-fallback, gzip, security headers і `no-store` для `config.js`/`index.html`; жодних захардкоджених prod-хостів; `ApiService` і UI-спеки/збірка зелені.
* [ ] `erp_gateway` — єдина API-точка входу в compose (`127.0.0.1:5010`), `erp_api` внутрішній; сервіси/gateway мають анонімні внутрішні `/health/live|ready` і `/metrics`, Prometheus скрейпить gateway, сервіси, моноліт і postgres; role-gated `/health*` моноліту не зламано.
* [ ] Секрети — через env/`.env`/User Secrets; `.env` не в git і не в образах; `.env.example` документує `POSTGRES_PASSWORD` та наявні змінні; жодних паролів у Dockerfile/образах.
* [ ] `scripts/smoke.ps1` проходить на чистому volume і без реальних зовнішніх API; CI збирає всі образи, перевіряє `docker compose config` і smoke; холодний старт та перезапуск окремого сервісу перевірені; README/`README.ua.md`/`ERP.API.http`/`ARCHITECTURE.md`/ADR 0011/`Docs/STATE.md` оновлені; ревʼю-субагенти пройдені.
