# 📋 План: спостережуваність і безпека в Kubernetes (Stage 37)

> ⚠️ **Не починайте Stage 37, доки не оновите цей план.** Це драфт, написаний до реалізації Stage 31–36: він може посилатися на проєкти, ендпоінти та конфігурацію, яких ще немає в коді. Перед стартом актуалізуйте його за зразком переписаних планів Stage 34/35 — додайте блок «Фактичний стан коду на <дата>», зафіксуйте обов'язкові передумови (Stage 36) і чітко відокремте наявне від запланованого.

Після розділення на сервіси «щось повільно» або «замовлення застрягло» вже не діагностується одним логом. Цей етап впроваджує наскрізне трасування, метрики й централізовані логи, а також посилює безпеку: JWKS, ізоляція мережі, сканування образів, ротація секретів і політики Pod Security.

> **Стан на старт (після Stage 36):** стек працює в Kubernetes; кожен сервіс має `/health/live|ready` і `/metrics`; RabbitMQ і PostgreSQL — операторні кластери; є базові Prometheus/Grafana контейнери зі Stage 29 (локально), але без єдиного колектора трасувань і без алертів на черги/саги.

---

## 🧭 Ключові рішення етапу

* **OpenTelemetry як єдиний стандарт.** Трасування, метрики й логи — через OTel SDK і OTel Collector; жодних vendor-specific SDK у коді сервісів.
* **Один `TraceId` на весь бізнес-процес.** HTTP → gateway → сервіс → БД → RabbitMQ-повідомлення → consumer. `CorrelationId` дублює `TraceId` у бізнес-логах і UI-помилках (без розкриття внутрішніх деталей).
* **RED + USE + бізнес-метрики.** Для API — Rate/Errors/Duration; для ресурсів — Utilization/Saturation/Errors; для бізнесу — кількість замовлень, час саги, outbox lag, DLQ, розмір черг.
* **Логи — структурований JSON у stdout.** Serilog → Fluent Bit → Loki; кореляція за `TraceId`/`SpanId`/`ServiceName`.
* **Алерти — на симптоми, не на кожну подію.** DLQ > 0, p95 latency > SLO, error rate > 2%, saga stuck > 5 хв, outbox lag > 100, backup failed, cert expiry < 14 днів.
* **Безпека за замовчуванням.** JWT валідовується в gateway і сервісах (JWKS), внутрішні виклики — окремий audience/клієнт, NetworkPolicies default-deny, образи скануються, секрети ротуються.
* **Українські тексти.** Алерти/дашборди — українською або двомовні; повідомлення користувачу — лише українською, без стектрейсів.
* **Світла тема UI.** Нові адмін-сторінки (DLQ, саги, health) — за `AGENTS.md`: унікальні `id`, `UiTable`, `UiModal`, кнопки `gap-3 pt-2`.

---

## 📡 Крок 1. Трасування (OpenTelemetry + Tempo/Jaeger)

* [ ] Додати в кожен сервіс пакети:
  * `OpenTelemetry.Extensions.Hosting`;
  * `OpenTelemetry.Instrumentation.AspNetCore`, `.Http`, `.EntityFrameworkCore`;
  * `OpenTelemetry.Exporter.OpenTelemetryProtocol`;
  * `OpenTelemetry.Instrumentation.Runtime` (метрики).
* [ ] Налаштувати `AddOpenTelemetry().WithTracing(t => t
    .AddAspNetCoreInstrumentation()
    .AddHttpClientInstrumentation()
    .AddEntityFrameworkCoreInstrumentation()
    .AddSource("MassTransit")
    .AddOtlpExporter())`, `ResourceBuilder` з `service.name`, `service.version`, `deployment.environment`.
* [ ] MassTransit: увімкнути `ActivitySource`/`Meter` (`MassTransit`), щоб publish/consume створювали span-и й прокидали `traceparent` у заголовках повідомлень.
* [ ] OTel Collector (Deployment + Service, OTLP gRPC/HTTP) → export у Tempo (або Jaeger) + Prometheus (метрики).
  * sampling: dev — 100%, staging/prod — tail-based (100% помилок, 10% успішних);
  * batch, memory_limiter, retry.
* [ ] Перевірити наскрізний ланцюг: `POST /api/orders` → gateway span → Sales span → `ReserveStockCommand` → Inventory span → `StockReserved` → Sales span.
* [ ] Додати `TraceId` у відповідь помилки (заголовок `X-Trace-Id`) для підтримки.

---

## 📈 Крок 2. Метрики (Prometheus + Grafana)

* [ ] Prometheus Operator (`ServiceMonitor`/`PodMonitor`) для:
  * кожного сервісу (`/metrics`);
  * PostgreSQL (CloudNativePG exporter);
  * RabbitMQ (`rabbitmq_prometheus`);
  * OTel Collector;
  * node-exporter/kube-state-metrics (стандартний стек).
* [ ] Бізнес-метрики в коді (через `Meter`):
  * `erp_orders_created_total`, `erp_orders_failed_total`, `erp_order_saga_duration_seconds`;
  * `erp_invoices_issued_total`, `erp_invoices_paid_total`;
  * `erp_stock_reservations_active`, `erp_stock_reservation_failures_total`;
  * `erp_outbox_pending`, `erp_outbox_failed_total`;
  * `erp_dlq_messages_total{queue}`;
  * `erp_rates_refresh_last_success_timestamp`.
* [ ] Grafana як code (ConfigMap/`GrafanaDashboard` CRD):
  * «Огляд»: RPS, error rate, p50/p95/p99, pod-и, CPU/memory;
  * «Сервіс» (шаблон): RED + залежності + черги;
  * «Саги»: стан, кількість stuck, час до завершення, компенсації;
  * «Черги»: ready/unacked, publish/consume rate, DLQ;
  * «Дані»: PostgreSQL connections/latency/replication, RabbitMQ memory/disk;
  * «Бізнес»: замовлення, інвойси, оплати, курси НБУ.
* [ ] SLO-панелі: availability 99.9%, latency p95 < 500 мс для читання, < 1.5 с для створення замовлення, error budget.

---

## 📝 Крок 3. Логи (Serilog + Fluent Bit + Loki)

* [ ] У кожному сервісі — Serilog JSON (`RenderedCompactJsonFormatter` або `CompactJsonFormatter`), поля `service`, `version`, `environment`, `TraceId`, `SpanId`, `CorrelationId`, `UserId?`.
* [ ] Заборонити логування PII/секретів: маскування email/телефону/токенів; `RequestLogging` без body для auth.
* [ ] Fluent Bit DaemonSet (або Grafana Alloy) → Loki; retention 14–30 днів; окремі стріми за `service`, `level`.
* [ ] Grafana: Loki datasource + derived field `TraceId` → перехід у Tempo.
* [ ] Аудит-логи (Stage 12) — окремий стрім `audit`, не змішувати з технічними.

---

## 🚨 Крок 4. Алерти

* [ ] Alertmanager + правила:
  * `ServiceDown` (up == 0, 2 хв);
  * `HighErrorRate` (5xx > 2% за 5 хв);
  * `HighLatency` (p95 > SLO 10 хв);
  * `DLQNotEmpty` (> 0 протягом 5 хв);
  * `OutboxBacklog` (> 100 протягом 10 хв);
  * `SagaStuck` (сага в нетермінальному стані > 5 хв);
  * `RabbitMqQueueBacklog` (ready > 1000 10 хв);
  * `PostgresConnectionsHigh` (> 80% max_connections);
  * `BackupFailed`, `CertificateExpiringSoon`, `PodCrashLooping`.
* [ ] Маршрутизація: критичні — телефон/Telegram/Slack, попередження — email; `inhibit` для каскадних алертів.
* [ ] Кожен алерт має runbook-посилання (`Docs/Runbooks/...`).
* [ ] Перевірити алерти через `promtool test rules` і штучні інциденти (kill pod, заповнити DLQ).

---

## 🔐 Крок 5. Автентифікація та авторизація

* [ ] Core/Identity віддає JWKS (`/api/auth/jwks`); gateway і сервіси валідовують підпис, `iss`, `aud`, `exp`, `nbf`.
* [ ] Окремі audience:
  * `ModuloERP.Angular` — токени для користувачів (фронтенд → gateway);
  * `ModuloERP.Internal` — service-to-service токени (client credentials або короткоживучі токени від Core).
* [ ] Ролі/політики (`Admin`, `Manager`, `WarehouseWorker`) — у токені; перевірка в кожному сервісі, не лише в gateway.
* [ ] Rate limiting: gateway (per-IP/per-user), окремі ліміти на `POST /api/orders`, `POST /api/finance/rates/refresh`.
* [ ] CORS: лише дозволені origin; у prod — той самий домен (без CORS).
* [ ] Сесії: короткоживучий access token (15–60 хв), refresh — за потреби; відкликання — через `jti`-blacklist або короткий TTL.
* [ ] Секрети: External Secrets + ротація; підтримка двох JWT-ключів під час ротації.

---

## 🛡 Крок 6. Безпека платформи

* [ ] `PodSecurity` `restricted` для namespace-ів застосунку.
* [ ] NetworkPolicies (Stage 36) перевірити: default-deny, дозволені лише потрібні напрямки; окремо — egress до зовнішнього НБУ API (`bank.gov.ua:443`).
* [ ] Сканування образів `Trivy` у CI (fail на `CRITICAL`/`HIGH` з фіксом); SBOM (`Syft`) і підпис (`cosign`) — опційно.
* [ ] `kube-bench`/`kubesec` для маніфестів; перевірка відсутності `privileged`, `hostPath`, `latest`.
* [ ] Залежності: `dotnet list package --vulnerable --include-transitive`, `npm audit` — у CI.
* [ ] mTLS між сервісами (Linkerd/Istio) — опційно; якщо вмикається, то після стабілізації трасування.
* [ ] OWASP-чекліст для API: валідація входу, ліміти розміру, захист від IDOR (перевірка `UserId` у Sales), SSRF (лише дозволені зовнішні хости), security headers.
* [ ] Аудит доступу до адмін-ендпоінтів (DLQ, rebuild, rates refresh) — лог із `UserId`.

---

## 🧪 План тестів

* [ ] `TracePropagationTests`: один `TraceId` у gateway, Sales, Inventory і в повідомленні RabbitMQ; `traceparent` не губиться.
* [ ] `MetricsTests`: `/metrics` містить бізнес-метрики; OTel Collector експортує їх у Prometheus; Grafana-панелі не порожні.
* [ ] `LoggingTests`: JSON-лог містить `TraceId`/`ServiceName`; PII маскована.
* [ ] `AlertRulesTests`: `promtool test rules` для критичних алертів.
* [ ] `SecurityTests`: без токена → 401; чужий `aud` → 401; прострочений токен → 401; `WarehouseWorker` → 403 на адмін-ендпоінтах.
* [ ] `NetworkPolicyTests` (kind): pod без мітки не достукається до БД/брокера; gateway — може.
* [ ] CI: Trivy, `dotnet list package --vulnerable`, `npm audit` — без критичних.
* [ ] Хаос-перевірка алертів: зупинити сервіс → `ServiceDown`; заповнити DLQ → `DLQNotEmpty`; перевірити доставку.

---

## 📚 Документація та фінальна верифікація

* [ ] Оновити `README.md`: як відкрити Grafana/Tempo/Loki, як знайти `TraceId`, де runbook-и.
* [ ] Створити `Docs/Runbooks/`: `observability.md`, `alerts.md`, `jwt-rotation.md`, `security-checklist.md`.
* [ ] ADR `Docs/ADR/0013-observability.md`, `0014-security-model.md`.
* [ ] Оновити `ARCHITECTURE.md`: секція «Observability» — OTel-трасування, централізовані логи (Loki), Alertmanager/SLO; модель безпеки (ротація JWKS, політики) — у відповідні розділи.
* [ ] Ручний E2E:
  1. створити замовлення → знайти один `TraceId` у Grafana Tempo (gateway → Sales → Inventory);
  2. згенерувати 500-помилку → алерт `HighErrorRate` у Alertmanager;
  3. заповнити DLQ тестовим повідомленням → алерт + runbook;
  4. перевірити JWKS-ротацію: новий ключ, старі токени ще валідні до завершення TTL.
* [ ] `dotnet test`, `ng test`, `ng build` — зелені.

---

## 🚫 Поза межами Stage 37

* Повний service mesh і policy engine (OPA/Gatekeeper) — за потреби пізніше.
* SIEM/довгострокове зберігання аудиту (окремий проєкт).
* Penetration test сторонньою командою (чекліст підготовлено).
* Автоматичне усунення інцидентів (auto-remediation).
* Мультикластерна федерація Prometheus.

---

## ✅ Критерії готовності

* [ ] Наскрізне трасування працює для HTTP і RabbitMQ; `TraceId` доступний у логах, метриках і відповіді помилки.
* [ ] Prometheus збирає метрики сервісів, БД, брокера й OTel Collector; Grafana-дашборди наповнені.
* [ ] Логи централізовані (Loki), структуровані, без PII; перехід «лог → трейс» працює.
* [ ] Критичні алерти налаштовані й протестовані; кожен має runbook.
* [ ] JWT валідовується за JWKS у gateway і сервісах; audience/ролі перевіряються.
* [ ] Образи скануються, секрети ротуються, NetworkPolicies/PodSecurity увімкнені.
* [ ] SLO визначені й відображаються; є error budget.
* [ ] Усі тести й CI-перевірки зелені.
