# 📋 План: стійкість, контрактні тести, перемикання та виведення моноліту (Stage 38)

> ⚠️ **Не починайте Stage 38, доки не оновите цей план.** Це драфт, написаний до реалізації Stage 31–37: він може посилатися на проєкти, ендпоінти та конфігурацію, яких ще немає в коді. Перед стартом актуалізуйте його за зразком переписаних планів Stage 34/35 — додайте блок «Фактичний стан коду на <дата>», зафіксуйте обов'язкові передумови (Stage 37) і чітко відокремте наявне від запланованого.

Фінальний етап міграції: доводимо систему до production-ready, перевіряємо її на збоях і навантаженні, виконуємо поетапне перемикання трафіку з моноліту на сервіси (canary) і демонтуємо `ERP.API`. Після цього етапу моноліт більше не є частиною архітектури.

> **Стан на старт (після Stage 37):** усі сервіси працюють у Kubernetes з власними БД, трасуванням, метриками й алертами; gateway маршрутизує `/api/*` у сервіси, моноліт ще хостить fallback-маршрути й «мертвий» код виокремлених модулів; є прапорці відкату.

---

## 🧭 Ключові рішення етапу

* **Контракти — тести, а не обіцянки.** Consumer-driven contract tests (Pact) між Sales↔Inventory, Sales↔Finance, Finance↔Analytics; несумісна зміна контракту ламає CI до деплою.
* **Chaos як регулярна практика.** Toxiproxy для брокера/БД, видалення pod-ів, розрив мережі, «зависла» сага — у staging, за розкладом.
* **Навантаження вимірюємо до перемикання.** k6-сценарії та SLO-пороги; HPA/KEDA/пули налаштовуються за результатами.
* **Перемикання — canary, а не «великий перемикач».** 5% → 25% → 100% з автоматичним відкатом за метриками (Argo Rollouts або feature flags).
* **Міграції БД — expand/contract.** Спочатку додати нові колонки/таблиці, розгорнути код, який пише в обидва місця, потім прибрати старе.
* **Моноліт видаляється після «тихого» періоду.** Код, БД і прапорці прибираються лише після узгодженого періоду стабільності й бекапу.
* **Українські тексти, доступи, світла тема.** Адмін-інструменти (DLQ, саги, бекапи) — за `AGENTS.md`: унікальні `id`, `UiModal`, кнопки з `gap-3 pt-2`, лише `Admin`.

---

## 🧪 Крок 1. Повна тестова матриця

* [ ] **Unit** — бізнес-правила кожного сервісу (без БД/брокера), швидкі.
* [ ] **Architecture** — `ERP.ArchitectureTests`: заборони залежностей, контракти, шари (Stage 31).
* [ ] **Contract (Pact)**:
  * Sales (consumer) ↔ Inventory (provider): `ReserveStockCommand`, `StockReserved`, `StockReservationFailed`;
  * Sales ↔ Finance: `OrderCommittedIntegrationEvent`, `InvoicePaid`, `InvoiceVoided`, `RefundRequested`;
  * Finance ↔ Analytics: `InvoiceIssued`, `InvoicePaid`, `FinancialTransactionRecorded`;
  * публікація pact-файлів у broker/artifacts; `can-i-deploy` у CI.
* [ ] **Integration** — Testcontainers PostgreSQL + RabbitMQ для кожного сервісу; міграції з нуля; outbox/inbox; saga.
* [ ] **E2E** — Playwright через gateway: логін, створення замовлення, оплата, скасування, dashboard, курси НБУ, профіль.
* [ ] **Migration** — тести копіювання даних і паритету (Stage 32–34) як постійні тести на фікстурах.
* [ ] **Security** — OWASP-чекліст, RBAC-матриця, сканування залежностей/образів (Stage 37).
* [ ] CI-пайплайн: build → unit → architecture → contract → integration → image scan → deploy to staging → E2E → canary (production).

---

## 💥 Крок 2. Chaos і відмовостійкість

* [ ] Toxiproxy між сервісами та RabbitMQ/PostgreSQL у staging:
  * latency 500 мс/2 с на брокер → сага не зависає, retry працює;
  * розрив з'єднання з брокером на 60 с → outbox накопичується, після відновлення — доставляється;
  * latency на БД → таймаути API контрольовані, алерти спрацьовують.
* [ ] Pod kill: видалити pod Sales/Inventory під час активної саги → сага відновлюється з БД, без дублів.
* [ ] Node drain: `kubectl drain` → PDB не дає впасти нижче `minAvailable`, трафік не втрачається.
* [ ] Відмова RabbitMQ-ноди (3-нодний кластер) → quorum queue зберігає повідомлення, consumer-и перепідключаються.
* [ ] Відмова primary PostgreSQL (CloudNativePG failover) → сервіси перепідключаються, саги не втрачаються.
* [ ] Перевірити `terminationGracePeriodSeconds`: під час rolling update consumer завершує поточне повідомлення, а не обриває.
* [ ] Задокументувати результати у `Docs/Runbooks/chaos-drills.md` (дата, сценарій, результат, дії).

---

## 🔁 Крок 3. DLQ та «завислі» операції

* [ ] Адмін-інструменти (лише `Admin`):
  * `GET /api/admin/messaging/dlq` — список DLQ-повідомлень (тип, час, помилка, payload-прев'ю);
  * `POST /api/admin/messaging/dlq/{id}/replay` — повторна публікація;
  * `POST /api/admin/messaging/dlq/{id}/discard` — видалення з підтвердженням;
  * `GET /api/admin/sagas?state=stuck` — саги, що перевищили таймаут;
  * `POST /api/admin/sagas/{id}/retry` / `cancel` — ручне втручання.
* [ ] CLI/скрипт `scripts/dlq.ps1` для операцій без UI.
* [ ] Idempotency replay: повторне застосування не створює дублів (перевіряється тестом).
* [ ] Якщо додається Angular-сторінка «Черга повідомлень»: `page-admin-messaging`, `table-dlq`, `ui-modal`, кнопки `gap-3 pt-2`, українські тексти, `UiToasts` для результату.
* [ ] Runbook: «Що робити, якщо DLQ > 0» і «Що робити, якщо сага stuck».

---

## 📈 Крок 4. Навантаження та ємність

* [ ] k6-сценарії:
  * `smoke` — 1 VU, основні шляхи;
  * `load` — 50–100 VU, 10 хв: логін, список замовлень, створення замовлення, dashboard;
  * `stress` — до 300 VU, пошук межі;
  * `spike` — різкий стрибок ×5 на 1 хв;
  * `soak` — 2 год на 50 VU (витоки пам'яті, повільні запити).
* [ ] Пороги (SLO):
  * `GET`-ендпоінти: p95 < 300 мс, p99 < 800 мс, error rate < 0.5%;
  * `POST /api/orders`: p95 < 1.5 с (включно з резервуванням);
  * `POST /api/finance/rates/refresh`: < 10 с (зовнішній НБУ).
* [ ] За результатами: налаштувати `maxReplicas`, KEDA-пороги, `Npgsql Maximum Pool Size`, `PrefetchCount`, кількість реплік БД.
* [ ] Перевірити деградацію: при перевантаженні — `429`/`503` з `Retry-After`, а не таймаути й каскадні падіння.
* [ ] Зафіксувати capacity plan: скільки VU/замовлень на репліку, скільки пам'яті/CPU, скільки connections.

---

## 🚦 Крок 5. Підготовка даних і перемикання

* [ ] **Expand/contract** для всіх схем:
  1. expand: додати нові об'єкти, сумісні зі старою й новою версією;
  2. deploy: код пише в нове, читає з нового з fallback;
  3. backfill: скрипт переносить історичні дані (батчами, ідемпотентно);
  4. verify: кількості, контрольні суми, вибіркові записи;
  5. contract: прибрати старі колонки/таблиці після «тихого» періоду.
* [ ] Backfill-скрипт `scripts/backfill-*.sql`/`.ps1`: батчі по 10k, `ON CONFLICT DO NOTHING`, лог прогресу, можливість продовжити з місця зупинки.
* [ ] Верифікація: `Orders.TotalAmount = sum(OrderItems.LineTotal)`, `Stocks.Quantity = sum(movements)`, `Invoices` без сиріт, `Analytics` KPI = еталон.
* [ ] Feature flags: `Gateway:Routes:*:Target=monolith|service`, `Sales:SagaEnabled`, `Analytics:ProjectionMode`.
* [ ] Canary (Argo Rollouts або gateway-ваги):
  * 5% трафіку → 30 хв спостереження (5xx, latency, DLQ, саги);
  * 25% → 2 год; 100% → 24 год;
  * автоматичний відкат за умовою (error rate > 2%, p95 > SLO).
* [ ] «Тихе вікно»: після 100% — 1–2 тижні спостереження, потім видалення fallback-маршрутів.

---

## 🧹 Крок 6. Виведення моноліту з експлуатації

* [ ] Видалити з `ERP.API`:
  * контролери виокремлених модулів;
  * `DbContext`-реєстрації та connection string до спільної БД;
  * MediatR-обробники міжконтекстних подій, `OutboxProcessor` (Stage 23), застарілі міграції;
  * `Modules:*.Enabled`-прапорці.
* [ ] Вирішити долю `ERP.Core`: shared-примітиви (`IntegrationEvent`, exceptions, `ICatalogReader`) переносяться в `ERP.SharedKernel`/`ERP.Contracts`; `ERP.Core` як бібліотека може лишитися лише для Core-сервісу.
* [ ] Архівувати й видалити стару БД `modulo_erp_db` після:
  * фінального бекапу (`pg_dump` + зберігання в S3, термін — за політикою);
  * підтвердження паритету даних;
  * «тихого» періоду.
* [ ] Оновити `ModuloERP.slnx`: лишити `ERP.Contracts`, `ERP.Messaging`, `ERP.SharedKernel`, сервіси, gateway, тести; видалити `ERP.API`, `ERP.Modules.*`.
* [ ] Оновити `.github/workflows`: видалити кроки моноліту, додати матрицю сервісів.
* [ ] Перевірити, що жоден сервіс не звертається до старої БД (пошук у коді/конфігах).

---

## 🛟 Крок 7. Disaster recovery

* [ ] RPO/RTO:
  * PostgreSQL — RPO ≤ 5 хв (WAL-архів), RTO ≤ 30 хв;
  * RabbitMQ — RPO = 0 для quorum-черг (реплікація), RTO ≤ 15 хв;
  * Kubernetes — відновлення з Git (Helm/Argo), RTO ≤ 30 хв.
* [ ] Тренування restore:
  * відновити CloudNativePG-кластер з бекапу в окремий namespace;
  * відновити RabbitMQ definitions (exchanges/queues/policies) і переконатися, що DLQ не втрачені;
  * запустити сервіси на відновлених даних, прогнати smoke.
* [ ] Бекап-політика: щоденні повні + WAL; перевірка `ScheduledBackup`; алерт `BackupFailed`.
* [ ] Runbook `Docs/Runbooks/disaster-recovery.md` з покроковими командами.

---

## 📚 Документація та фінальна верифікація

* [ ] Оновити `README.md`: фінальна архітектура, матриця сервісів/БД, діаграма, як запустити локально й у кластері, SLO, runbook-и.
* [ ] `Docs/Architecture/` — актуальні context map, event catalog, ADR (усі етапи 30–38).
* [ ] `Docs/Runbooks/` — deploy, rollback, DLQ, saga stuck, DR, chaos drills, ротація ключів.
* [ ] Видалити застарілі плани/посилання на моноліт; оновити `ERP_Development_Plan.md` (модульний моноліт → мікросервіси).
* [ ] Оновити `ARCHITECTURE.md` до фінального стану: мікросервісна архітектура без `ERP.API`-моноліту, повна схема сервісів/БД/подій через gateway, посилання на ADR і runbook-и; оновити header-нотатку про граф GitNexus.
* [ ] Фінальний E2E:
  1. чистий кластер → `helm install` → smoke;
  2. реєстрація → активація → логін → замовлення → склад → інвойс → оплата → dashboard;
  3. canary-перемикання на 100% → моноліт вимкнено → усі сценарії працюють;
  4. chaos: kill pod + broker latency + DB failover → система відновлюється, алерти спрацювали;
  5. restore БД з бекапу → дані консистентні.
* [ ] `dotnet test`, `ng test`, `ng build`, k6 smoke, `helm test` — зелені.

---

## 🚫 Поза межами Stage 38

* Active-active мультирегіон і глобальна консистентність.
* Повний event sourcing і вічне зберігання всіх подій.
* Міграція фронтенду на мікрофронтенди.
* Заміна RabbitMQ на Kafka.
* Автоматичне самовідновлення без людини (self-healing окрім стандартних probes/HPA).

---

## ✅ Критерії готовності

* [ ] Контрактні, інтеграційні, E2E, chaos і load-тести проходять; SLO виміряні й виконані.
* [ ] DLQ та «завислі» саги мають інструменти перегляду/повтору й runbook.
* [ ] Дані перенесені, паритет підтверджений, expand/contract завершено.
* [ ] Canary-перемикання на 100% виконано; fallback на моноліт вимкнено.
* [ ] `ERP.API` і `ERP.Modules.*` видалені з рішення; стара БД заархівована й видалена.
* [ ] Disaster recovery перевірений тренуванням; RPO/RTO задокументовані.
* [ ] README, архітектурні документи й runbook-и описують фінальний стан.
* [ ] Усі CI-перевірки зелені; реліз і відкат перевірені в кластері.
