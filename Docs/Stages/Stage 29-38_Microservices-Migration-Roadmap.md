# 🗺️ Дорожня карта: міграція ModuloERP з модульного моноліту на мікросервіси (RabbitMQ + Kubernetes)

Цей документ — індекс і стратегія серії етапів **Stage 30–38**, які перетворюють поточний модульний моноліт (`ERP.API` + `ERP.Core` + `ERP.Modules.*`, одна PostgreSQL БД зі схемами `core`/`inventory`/`sales`/`finance`/`analytics`, in-process MediatR) на набір незалежних сервісів, що обмінюються подіями через **RabbitMQ** і розгортаються в **Kubernetes**.

> **Стан на старт (після Stage 29):** моноліт .NET 10 + Angular 21, PostgreSQL 17 у `docker-compose.yml`, JWT-авторизація (`Admin`/`Manager`/`WarehouseWorker`), MediatR-події в межах процесу, Transactional Outbox (`core."OutboxMessages"`, Stage 23), CQRS read models (`analytics`, Stage 22), Finance/Inventory/Sales/Analytics-модулі. Один API-хост, один connection string, одна БД. Контейнеризації сервісів і Kubernetes немає.

> **Статус:** усі етапи нижче — **план**. Нічого з Stage 30–38 ще не реалізовано.

> **Передумови:** міграція спирається на Stage 22 (CQRS read models) і Stage 23 (Transactional Outbox) — без них Stage 30 втрачає сенс; Stage 29 (Health Checks/метрики) бажаний, але не блокуючий. Stage 20/21/28 (Purchasing, CRM, Delivery) — опційні: якщо вони ще не реалізовані, відповідні сервіси створюються пізніше за тим самим шаблоном, а посилання на них у текстах означають «модуль, коли він з'явиться».

---

## 🎯 Цільовий стан

```text
                       ┌────────────────────┐
   Browser ──────────► │  Angular SPA       │  (nginx, runtime config)
                       └─────────┬──────────┘
                                 │ HTTPS /api
                       ┌─────────▼──────────┐
                       │  API Gateway       │  YARP: маршрутизація, JWT,
                       │  (ERP.Gateway)     │  rate limit, correlation-id
                       └──┬────┬────┬────┬──┘
             ┌────────────┘    │    │    └────────────┐
        ┌────▼─────┐     ┌─────▼──┐ │ ┌────▼──────┐ ┌▼──────────┐
        │  Sales   │     │Inventory│ │ │  Finance  │ │ Analytics │
        └────┬─────┘     └────┬────┘ │ └────┬──────┘ └┬──────────┘
             │                │      │      │         │
             │        ┌───────▼──────┴──────▼─────────▼──────┐
             └───────►│  RabbitMQ: topic exchange erp.events  │
                      │  quorum queues + DLQ + retry          │
                      └───────────────────┬───────────────────┘
                                          │
                                  ┌───────▼────────┐
                                  │   Core/Identity │  (users, catalog, JWT)
                                  └────────────────┘

Кожен сервіс: власна БД (database-per-service), власні міграції,
Outbox + Inbox, `/health/live|ready`, метрики, трасування.
```

**Базові принципи міграції:**

1. **Strangler Fig, а не «великий перепис».** Моноліт продовжує працювати; сервіси виокремлюються по одному, трафік перемикається через gateway і feature flags. На кожному кроці систему можна відкотити.
2. **Database-per-service.** Схеми `inventory`, `sales`, `finance`, `analytics`, `core` переїжджають у окремі бази (`erp_inventory`, `erp_sales`, `erp_finance`, `erp_analytics`, `erp_core`). Жодних прямих SQL-joins між сервісами — лише API або проєкції з подій.
3. **Асинхронність за замовчуванням, синхронність — виняток.** Міжконтекстні побічні ефекти (інвойси, read models, сповіщення, CRM) ідуть через RabbitMQ. Синхронні виклики лишаються тільки там, де користувач очікує негайну відповідь (перевірка залишку під час створення замовлення) — через gateway/HTTP або request-response.
4. **Контракти — окремий артефакт.** `ERP.Contracts` з версіонованими integration events/DTO; модулі більше не посилаються один на одного.
5. **Ідемпотентність і at-least-once.** Кожен consumer має Inbox/дедуплікацію за `MessageId`; кожен publisher — Outbox у тій самій транзакції, що й бізнес-дані.
6. **Спостережуваність з першого дня.** `CorrelationId`/`TraceId` наскрізно (HTTP → повідомлення → БД), RED-метрики, централізовані логи, DLQ-алерти.
7. **Безпека не послаблюється.** JWT перевіряється в gateway і в кожному сервісі (JWKS), внутрішні виклики — service-to-service auth/mTLS, NetworkPolicies, секрети поза git.
8. **UI не ламається.** Контракти зовнішніх API для Angular залишаються сумісними (`/api/...`), усі тексти — українською, дизайн-система за `AGENTS.md` (світла тема, унікальні `id`, правила модальних вікон).

---

## 🧩 Цільові сервіси та власність даних

| Сервіс | Відповідальність | Дані (БД) | Джерело в моноліті |
|---|---|---|---|
| `ERP.Gateway` | Маршрутизація, JWT, CORS, rate limiting, correlation-id | — | `ERP.API` маршрути |
| `ERP.Services.Core` | Користувачі, ролі, реєстрація/схвалення, JWT issuer, каталог товарів | `erp_core` (`Users`, `Items`) | `ERP.Core` |
| `ERP.Services.Inventory` | Склади, залишки, журнал рухів, резервування | `erp_inventory` (`Warehouses`, `Stocks`, `StockMovements`, `Reservations`) | `ERP.Modules.Inventory` |
| `ERP.Services.Sales` | Замовлення, статуси, оркестрація оформлення (saga) | `erp_sales` (`Orders`, `OrderItems`, `SagaState`) | `ERP.Modules.Sales` |
| `ERP.Services.Finance` | Інвойси, дохід/витрати, курси НБУ, `PaymentStatus`-синхронізація | `erp_finance` (`Invoices`, `InvoiceItems`, `FinancialTransactions`, `CurrencyRates`) | `ERP.Modules.Finance` |
| `ERP.Services.Analytics` | Read models, KPI, low-stock, звіти | `erp_analytics` (проєкції) | `ERP.Modules.Analytics` |
| `ERP.Services.Purchasing` | Постачальники, закупівлі, reorder points | `erp_purchasing` | Stage 20 (після реалізації) |
| `ERP.Services.Crm` | Клієнти, лояльність, LTV/RFM | `erp_crm` | Stage 21 (після реалізації) |
| `ERP.Services.Delivery` | Доставка, фіскалізація | `erp_delivery` | Stage 28 (після реалізації) |
| `erp-frontend` | Angular SPA + nginx | — | `erp-frontend` |

> **Порядок виокремлення:** Inventory → Sales → Finance → Analytics → Core/Identity. Inventory першим, бо він найменш зв'язаний; Core/Identity — останнім, бо від нього залежить логін усіх інших сервісів. Purchasing/CRM/Delivery виокремлюються за тим самим шаблоном після того, як їх реалізовано в моноліті (або одразу будуються як сервіси, якщо міграція випереджає Stage 20/21/28).

---

## 📅 Етапи

| # | Етап | Головний результат | Залежності |
|---|---|---|---|
| **30** | [RabbitMQ + MassTransit](Stage%2030_RabbitMQ-Event-Bus-Plan.md) | Зовнішня шина подій, `ERP.Contracts`, `ERP.Messaging`, EF Outbox/Inbox, DLQ, dual-publish | Stage 23 (Outbox), Stage 29 |
| **31** | [Межі сервісів і розв'язання модулів](Stage%2031_Service-Boundaries-Decoupling-Plan.md) | Context map, ADR, прибрано прямі залежності Finance→Sales, Analytics→{Core,Inventory,Sales}, архітектурні тести | Stage 30 |
| **32** | [API Gateway + Inventory-сервіс](Stage%2032_Api-Gateway-Inventory-Extraction-Plan.md) | `ERP.Gateway` (YARP), `ERP.Services.Inventory` з власною БД, cutover через proxy | Stage 31 |
| **33** | [Sales-сервіс + Saga](Stage%2033_Sales-Service-Saga-Plan.md) | `ERP.Services.Sales`, `OrderFulfillmentSaga`, резервування залишків, компенсації, idempotency key | Stage 32 |
| **34** | [Finance, Analytics і Core/Identity](Stage%2034_Finance-Analytics-Services-Plan.md) | Останні бізнес-сервіси з власними БД; інвойси з подій, курси НБУ, read models, JWKS | Stage 33 |
| **35** | [Контейнеризація та compose](Stage%2035_Containerization-Compose-Plan.md) | Dockerfile на кожен сервіс, повний локальний стек, міграційні job-и | Stage 32 (далі — паралельно з 33–34) |
| **36** | [Розгортання в Kubernetes](Stage%2036_Kubernetes-Deployment-Plan.md) | Helm/Kustomize, Ingress, HPA/KEDA, PostgreSQL і RabbitMQ оператори, NetworkPolicies | Stage 35 |
| **37** | [Спостережуваність і безпека](Stage%2037_Observability-Security-Plan.md) | OTel-трасування, Prometheus/Grafana/Loki, алерти, JWKS, сканування образів | Stage 36 |
| **38** | [Стійкість, перемикання, виведення моноліту](Stage%2038_Resilience-Cutover-Decommission-Plan.md) | Контрактні/chaos/load-тести, canary, міграція даних, rollback, демонтаж `ERP.API` | Stage 37 |

**Графік залежностей:**

```text
30 ──► 31 ──► 32 ──► 33 ──► 34
               │            │
               └──► 35 ──► 36 ──► 37 ──► 38
```

> 35 (контейнеризація) можна починати одразу після 32 і вести паралельно з 33–34: кожен новий сервіс одразу отримує Dockerfile і місце в compose-стеку.

---

## 📨 Каталог інтеграційних подій (цільовий)

| Подія | Publisher | Основні споживачі | Призначення |
|---|---|---|---|
| `OrderSubmittedIntegrationEvent` | Sales | Analytics, CRM | Замовлення створено (чернетка/очікує резерву) |
| `OrderCommittedIntegrationEvent` | Sales | Finance, Analytics, CRM | Замовлення зафіксовано → інвойс, метрики, LTV |
| `OrderCancelledIntegrationEvent` | Sales | Inventory, Finance, Analytics, CRM | Скасування → звільнення резерву, сторно, перерахунок |
| `OrderStatusChangedIntegrationEvent` | Sales | Analytics, CRM, Delivery | Зміна логістичного статусу |
| `StockReservedIntegrationEvent` / `StockReservationFailedIntegrationEvent` | Inventory | Sales (saga) | Результат резервування |
| `StockLevelChangedIntegrationEvent` | Inventory | Analytics, Purchasing | Залишки для read models і reorder |
| `StockMovementRecordedIntegrationEvent` | Inventory | Analytics | Журнал рухів у проєкції |
| `WarehouseChangedIntegrationEvent` | Inventory | Analytics | Зміни складів: read models і денормалізовані назви у стокових проєкціях (додано у Stage 30 Крок 2 — контракт уже залежний для Analytics-проєкцій) |
| `InvoiceIssuedIntegrationEvent` | Finance | Sales, Analytics | Рахунок виставлено |
| `InvoicePaidIntegrationEvent` / `InvoiceVoidedIntegrationEvent` | Finance | Sales, Analytics, CRM | Оплата/сторно → `Order.PaymentStatus` |
| `PaymentStatusChangedIntegrationEvent` | Sales | Analytics, CRM | Підтвердження зміни статусу оплати |
| `ItemChangedIntegrationEvent` | Core | Inventory, Sales, Analytics | Каталог (name/price) для проєкцій |
| `CustomerRegisteredIntegrationEvent` | Core | CRM | Новий користувач/клієнт |
| `PurchaseOrderReceivedIntegrationEvent` | Purchasing | Inventory, Finance, Analytics | Надходження на склад |

**Правила контрактів:** суфікс `IntegrationEvent`, незмінні `record`-типи в `ERP.Contracts`, `MessageId`/`OccurredAt`/`CorrelationId`/`CausationId` у конверті, версія в імені типу (`V1`) за потреби зворотної сумісності, заборона прямих посилань на EF-сутності інших сервісів.

---

## ⚠️ Ключові ризики та їх пом'якшення

| Ризик | Вплив | Пом'якшення |
|---|---|---|
| Подвійні записи під час dual-run | Дублікати інвойсів/рухів | Idempotency key + Inbox + унікальні індекси (`Invoices.OrderId`, `StockMovements.Reference`) |
| Втрата подій при падінні брокера | Непоопрацьовані інвойси/проєкції | Outbox у БД + retry + DLQ + алерти на lag |
| Розподілені транзакції (замовлення ↔ склад ↔ фінанси) | Неузгоджені стани | Saga з явними компенсаціями, TTL резерву, ідемпотентні команди |
| Зміна контрактів під час міграції | Падіння consumer-ів | Версіонування подій, contract tests, deploy publisher → consumer |
| Прямі SQL-join між сервісами | Неможливість масштабувати | Архітектурні тести, read models, заборона спільних DbContext |
| Секрети/образи в git | Інцидент безпеки | External Secrets + sealed secrets, Trivy/scan у CI |
| Відсутність зворотного шляху | Довгий простій | Feature flags, canary, rollback-план у кожному етапі |

---

## 📌 Наскрізні вимоги до кожного етапу

* [ ] Усі нові тексти (помилки, логи, UI) — українською; UI — за `AGENTS.md` (світла тема, `id` за палітрою `page-/table-/form-/btn-/modal-`).
* [ ] Кожен сервіс має `/health/live`, `/health/ready`, `/metrics`, OpenAPI (Swagger) і версію в заголовку `X-Service-Version`.
* [ ] Кожен publisher пише через Outbox, кожен consumer має Inbox; повторна доставка не змінює стан.
* [ ] Міграції БД запускаються окремим кроком (job/init container), а не на старті всіх реплік.
* [ ] Конфігурація — лише через environment variables / ConfigMap / Secret; жодних паролів у репозиторії.
* [ ] На кожному етапі оновлювати `ARCHITECTURE.md` під фактичний стан (сервіси, схеми БД, події, топологія, observability), а не лише README та ADR.
* [ ] Кожен етап завершується зеленими `dotnet build`, `dotnet test`, `ng build`, `ng test` (або задокументованою причиною, чому фронтенд не змінювався).
* [ ] Rollback-план описаний до початку cutover, а не після.

---

## ✅ Критерії готовності всієї міграції

* [ ] Усі бізнес-сервіси мають власні БД; жодних спільних таблиць і міжсервісних SQL-join.
* [ ] Обмін між сервісами — лише через RabbitMQ (події/команди) або задокументовані HTTP-контракти через gateway.
* [ ] `ERP.API`-моноліт виведено з експлуатації; фронтенд працює через gateway без змін маршрутів.
* [ ] Кластер Kubernetes розгортає весь стек з Git (Helm/Kustomize + CI/CD), є health-probes, HPA, PDB, NetworkPolicies.
* [ ] Трасування наскрізне: один `TraceId` видно в gateway, сервісі, БД-запиті та повідомленні.
* [ ] DLQ, outbox lag і saga timeouts мають алерти; є runbook для повторної обробки.
* [ ] Проведено canary-перемикання, load-тест, chaos-тест і тренування restore БД.
* [ ] `README.md`, `Docs/Stages/` і ADR описують цільову архітектуру та експлуатацію.

---

## 🚫 Поза межами цієї міграції

* Переписування бізнес-логіки модулів «з нуля» — міграція переносить наявну логіку, а не змінює правила.
* Мультитенантність (per-tenant БД/ізоляція) — окремий проєкт.
* Перехід на інший брокер (Kafka/Azure Service Bus) — RabbitMQ обрано як цільовий.
* Service mesh (Istio/Linkerd) у повному обсязі — лише за потреби mTLS, не обов'язково.
* Повний перехід на event sourcing — використовуємо CQRS-проєкції, не ES.
* Міграція фронтенду на мікрофронтенди — SPA лишається монолітною.
