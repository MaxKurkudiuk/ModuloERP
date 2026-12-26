# 📋 План: розгортання в Kubernetes (Stage 36)

> ⚠️ **Не починайте Stage 36, доки не оновите цей план.** Це драфт, написаний до реалізації Stage 31–35: він може посилатися на проєкти, порти, ендпоінти та номери ADR, яких ще немає в коді. Перед стартом актуалізуйте його за зразком переписаних планів Stage 34/35 — додайте блок «Фактичний стан коду на <дата>», зафіксуйте обов'язкові передумови (Stage 35) і чітко відокремте наявне від запланованого.

Стек зі Stage 35 переноситься в Kubernetes: Helm-чарт (або Kustomize) для всіх сервісів, Ingress із TLS, PostgreSQL і RabbitMQ як операторні кластери, probes, ресурси, HPA/KEDA, PDB, NetworkPolicies і GitOps-сумісна структура. Локально — kind/k3d, у staging/prod — той самий чарт з іншими `values`.

> **Стан на старт (після Stage 35):** повний compose-стек працює локально; образи збираються; міграції — окремий `ERP.Migrator`; фронтенд має runtime `config.js`; health-ендпоінти `/health/live|ready` і `/metrics` є в кожного сервісу.

---

## 🧭 Ключові рішення етапу

* **Helm як основний пакувальник.** Один чарт `deploy/helm/modulo-erp` з generic-шаблонами для сервісів і `values-{env}.yaml`; Kustomize — опційно для простих overlay-ів. Argo CD/Flux сумісні з чартом.
* **Data-сервіси — оператори.** PostgreSQL — **CloudNativePG** (`Cluster` CRD, 3 інстанси, PITR-бекапи), RabbitMQ — **RabbitMQ Cluster Operator** (3 ноди, quorum queues, persistence). Не саморобні StatefulSet-и.
* **Один вхід — Ingress.** `erp.example.com` → frontend; `/api` → gateway; TLS через cert-manager (Let's Encrypt або внутрішній CA).
* **Міграції — Helm pre-upgrade Job / Argo CD PreSync hook.** Один екземпляр, `pg_advisory_lock`, retry; репліки сервісів стартують лише після успіху.
* **Автомасштабування за сигналом.** HPA для API за CPU/RPS, KEDA для consumer-ів за довжиною черги RabbitMQ; мінімум 2 репліки для stateless-сервісів, PDB — щоб rolling update не обнуляв доступність.
* **Безпека за замовчуванням.** `runAsNonRoot`, `readOnlyRootFilesystem`, `drop: [ALL]`, `seccompProfile: RuntimeDefault`, NetworkPolicy default-deny, секрети через External Secrets/Sealed Secrets.
* **Українські тексти, світла тема.** UI не змінюється; будь-які адмін-сторінки — за `AGENTS.md`.

---

## 🏗 Крок 1. Структура репозиторію

```text
deploy/
  helm/
    modulo-erp/
      Chart.yaml
      values.yaml
      values-dev.yaml
      values-staging.yaml
      values-prod.yaml
      templates/
        _helpers.tpl
        service-deployment.yaml   # generic для stateless-сервісів
        service-service.yaml
        service-hpa.yaml
        service-pdb.yaml
        gateway-ingress.yaml
        frontend-deployment.yaml
        configmap-frontend.yaml
        migrate-job.yaml
        networkpolicy.yaml
        serviceaccount.yaml
  clusters/
    kind/cluster.yaml
    k3d/cluster.yaml
  argocd/
    application.yaml
```

* [ ] Створити чарт і generic-шаблон, що приймає список сервісів у `values.yaml`:
  ```yaml
  services:
    core:       { image: modulo-erp/core,       port: 8080, replicas: 2, cpu: "100m", memory: "256Mi" }
    inventory:  { image: modulo-erp/inventory,  port: 8080, replicas: 2, cpu: "100m", memory: "256Mi" }
    sales:      { image: modulo-erp/sales,      port: 8080, replicas: 2, cpu: "100m", memory: "256Mi", consumers: true }
    finance:    { image: modulo-erp/finance,    port: 8080, replicas: 2, cpu: "100m", memory: "256Mi" }
    analytics:  { image: modulo-erp/analytics,  port: 8080, replicas: 2, cpu: "100m", memory: "256Mi", consumers: true }
    gateway:    { image: modulo-erp/gateway,    port: 8080, replicas: 2, cpu: "100m", memory: "256Mi" }
  ```
* [ ] Namespace-и: `modulo-erp` (застосунок), `modulo-erp-data` (БД/брокер), `observability` (Stage 37); `ResourceQuota`/`LimitRange`.
* [ ] Локальний кластер: `kind create cluster --config deploy/clusters/kind/cluster.yaml` (Ingress ports 80/443, 3 worker-и).

---

## 📦 Крок 2. Deployments, probes, ресурси

* [ ] Deployment на сервіс:
  * `replicas` з values, `strategy: RollingUpdate` (`maxUnavailable: 0`, `maxSurge: 1`);
  * `startupProbe` → `/health/live` (failureThreshold 30, period 2s);
  * `readinessProbe` → `/health/ready` (period 5s);
  * `livenessProbe` → `/health/live` (period 10s);
  * `resources.requests/limits` (CPU/memory) з values;
  * `securityContext`: `runAsNonRoot: true`, `runAsUser: 10001`, `allowPrivilegeEscalation: false`, `readOnlyRootFilesystem: true`, `capabilities.drop: [ALL]`, `seccompProfile: RuntimeDefault`;
  * `topologySpreadConstraints` по зонах/нодах;
  * `terminationGracePeriodSeconds` ≥ 30 (дати сагам і consumer-ам завершити поточні повідомлення).
* [ ] `Service` ClusterIP на `http` порт.
* [ ] `ServiceAccount` без зайвих RBAC-прав (`automountServiceAccountToken: false`).
* [ ] `PodDisruptionBudget` `minAvailable: 1` для кожного stateless-сервісу.
* [ ] `ConfigMap` з несекретними налаштуваннями (`ASPNETCORE_ENVIRONMENT`, `RabbitMq__Host`, `Jwt__Issuer`, `Jwt__Audience`, `Analytics__ProjectionMode=Background`).
* [ ] `Secret` (або `ExternalSecret`) з `ConnectionStrings__*`, `RabbitMq__Password`, `Jwt__Secret`; `envFrom`/`valueFrom`.
* [ ] `imagePullPolicy: IfNotPresent`, `image.tag` = git SHA (ніколи `latest` у prod).

---

## 🚪 Крок 3. Ingress, TLS, frontend

* [ ] Встановити `ingress-nginx` (kind: hostPort або NodePort 30080/30443).
* [ ] Встановити `cert-manager` + `ClusterIssuer` (`letsencrypt-prod` для реального домену, `selfsigned` для dev).
* [ ] `Ingress`:
  ```yaml
  rules:
    - host: erp.example.com
      http:
        paths:
          - path: /api
            pathType: Prefix
            backend: { service: { name: gateway, port: { number: 8080 } } }
          - path: /
            pathType: Prefix
            backend: { service: { name: frontend, port: { number: 80 } } }
  tls:
    - hosts: [erp.example.com]
      secretName: erp-tls
  ```
* [ ] Анотації: `nginx.ingress.kubernetes.io/proxy-body-size`, timeout-и, `ssl-redirect`, `force-ssl-redirect`.
* [ ] Frontend Deployment: nginx-образ, `ConfigMap` з `config.js` (`apiBaseUrl: "/api"`), read-only rootfs + `emptyDir` для `/var/cache/nginx`, `/var/run`.
* [ ] Перевірити, що фронтенд відкривається за HTTPS і запити йдуть на gateway без CORS.

---

## 🐘 Крок 4. PostgreSQL (CloudNativePG)

* [ ] Встановити CloudNativePG Operator (Helm) у `modulo-erp-data`.
* [ ] `Cluster`:
  ```yaml
  apiVersion: postgresql.cnpg.io/v1
  kind: Cluster
  metadata: { name: erp-pg }
  spec:
    instances: 3
    postgresql:
      parameters: { max_connections: "200", shared_buffers: "256MB" }
    storage: { size: 20Gi, storageClass: standard }
    bootstrap:
      initdb:
        database: erp_core
        owner: erp_admin
        postInitSQL:
          - CREATE DATABASE erp_inventory;
          - CREATE DATABASE erp_sales;
          - CREATE DATABASE erp_finance;
          - CREATE DATABASE erp_analytics;
    backup:
      barmanObjectStore: { ... }   # S3/MinIO, retention 7d
  ```
* [ ] Сервіси підключаються до `erp-pg-rw.modulo-erp-data.svc` (read-write) з `sslmode=require`.
* [ ] Окремі `Database`-ресурси (або `postInitSQL`) на сервіс; окремі ролі/паролі (Secret на сервіс) — мінімум привілеїв.
* [ ] PITR-бекапи + щоденний `ScheduledBackup`; тренування restore — Stage 38.
* [ ] `PodMonitor` для метрик PostgreSQL (Stage 37).

---

## 🐇 Крок 5. RabbitMQ (Cluster Operator)

* [ ] Встановити RabbitMQ Cluster Operator + Messaging Topology Operator.
* [ ] `RabbitmqCluster`:
  ```yaml
  apiVersion: rabbitmq.com/v1beta1
  kind: RabbitmqCluster
  metadata: { name: erp-rabbit }
  spec:
    replicas: 3
    resources: { requests: { cpu: "200m", memory: "512Mi" }, limits: { memory: "1Gi" } }
    persistence: { storageClassName: standard, size: 10Gi }
    rabbitmq:
      additionalConfig: |
        default_queue_type = quorum
        consumer_timeout = 1800000
    override: { service: { spec: { type: ClusterIP } } }
  ```
* [ ] Облікові дані — згенерований Secret; сервіси отримують `RabbitMq__Host`, `Username`, `Password` через Secret.
* [ ] Топологія (exchanges/queues/DLQ) створюється MassTransit автоматично (`ConfigureEndpoints`); quorum queues — через `default_queue_type`.
* [ ] Політики: `ha-mode` не потрібен для quorum; TTL для DLQ — за потреби; `max-length` — щоб не з'їсти диск.
* [ ] `rabbitmq_prometheus` plugin увімкнений; ServiceMonitor для Prometheus (Stage 37).
* [ ] Перевірити поведінку при втраті однієї ноди: саги/консьюмери продовжують роботу, повідомлення не губляться.

---

## 🔁 Крок 6. Job міграцій і порядок релізу

* [ ] Helm `Job` з `helm.sh/hook: pre-install,pre-upgrade` (або Argo CD `PreSync`):
  * образ `ERP.Migrator` з тегом релізу;
  * `backoffLimit: 3`, `activeDeadlineSeconds: 600`, `restartPolicy: Never`;
  * `pg_advisory_lock`, щоб паралельні релізи не конфліктували.
* [ ] Репліки сервісів мають `initContainer`-очікування готовності БД/брокера (або `readinessProbe`), але **не** запускають міграції.
* [ ] Стратегія сумісності: спочатку deploy publisher-версії, потім consumer (expand/contract); для несумісних змін — паралельні `V2`-події.
* [ ] `helm upgrade --install modulo-erp deploy/helm/modulo-erp -n modulo-erp -f values-staging.yaml --wait --timeout 10m`.
* [ ] Відкат: `helm rollback modulo-erp <revision>` + окремий план для міграцій (міграції мають бути зворотносумісними).

---

## 📈 Крок 7. Масштабування та стійкість

* [ ] HPA на gateway і API-сервіси: `minReplicas: 2`, `maxReplicas: 6`, CPU 70% / memory 80%.
* [ ] KEDA `ScaledObject` для consumer-ів Sales/Analytics/Inventory:
  ```yaml
  triggers:
    - type: rabbitmq
      metadata:
        protocol: amqp
        queueName: sales-order-submitted
        mode: QueueLength
        value: "100"
  ```
* [ ] `minReplicaCount: 2`, `maxReplicaCount: 10`; scale-to-zero **не** використовувати для критичних consumer-ів.
* [ ] `PodDisruptionBudget` + `topologySpreadConstraints`; перевірити `kubectl drain` без простою.
* [ ] Ліміти `maxReplicas` узгодити з `max_connections` PostgreSQL (пул Npgsql на репліку).
* [ ] Черги DLQ моніторяться (Stage 37); `consumer_timeout` > максимального часу саги.

---

## 🔒 Крок 8. Мережа та секрети

* [ ] NetworkPolicy default-deny у `modulo-erp`:
  * ingress до сервісів лише з `gateway` (і з `observability` для `/metrics`);
  * egress до `erp-pg-rw`, `erp-rabbit`, DNS (`kube-dns`);
  * frontend — ingress лише з ingress-controller.
* [ ] `External Secrets Operator` + `SecretStore` (Vault/AWS SM) або `SealedSecrets`; жодних base64-секретів у git.
* [ ] Ротація `Jwt__Secret`: підтримка двох ключів (поточний/попередній) під час перехідного періоду; JWKS оновлюється.
* [ ] `PodSecurity` namespace label `pod-security.kubernetes.io/enforce: restricted`.
* [ ] `kubeconform`/`helm lint` у CI; перевірка, що жоден Deployment не має `:latest`.

---

## 🧪 План тестів

* [ ] `helm lint` і `helm template` для всіх values — без помилок.
* [ ] `kubeconform -strict` на згенерованих маніфестах.
* [ ] `kind`-кластер: `helm install` → усі pod-и `Ready`; `helm test`/smoke (логін, замовлення, інвойс).
* [ ] Перевірки probes: штучно зупинити сервіс → readiness падає, трафік не йде; liveness перезапускає.
* [ ] Міграційний Job: повторний `helm upgrade` не ламає схему; паралельний запуск двох Job-ів не дублює міграції.
* [ ] Масштабування: навантаження на чергу → KEDA піднімає репліки; черга порожня → повертається до `minReplicaCount`.
* [ ] Мережа: pod без дозволу не може достукатись до БД/брокера (NetworkPolicy).
* [ ] Відкат: `helm rollback` повертає попередню версію; сервіси здорові.

---

## 📚 Документація та фінальна верифікація

* [ ] Оновити `README.md`: передумови (kubectl, helm, kind), команди встановлення, доступи (Ingress, Grafana), troubleshooting.
* [ ] Додати `Docs/Runbooks/kubernetes-deploy.md`: реліз, відкат, ротація секретів, перевірка черг.
* [ ] ADR `Docs/ADR/0012-kubernetes-platform.md`: Helm vs Kustomize, оператори, політика релізів.
* [ ] Оновити `ARCHITECTURE.md`: секція «Deployment and CI» — розгортання в Kubernetes (Helm, оператори PostgreSQL/RabbitMQ, Ingress/TLS, HPA/KEDA); compose лишається для локальної розробки.
* [ ] Ручний E2E:
  1. створити kind-кластер → `helm install` → усі pod-и `Ready`;
  2. відкрити `https://erp.local` → логін → створити замовлення → інвойс;
  3. видалити один pod Sales → сага не втрачена, замовлення завершилось;
  4. `helm upgrade` з новим тегом → rolling update без downtime.
* [ ] `dotnet test`, `ng test`, `ng build` — зелені.

---

## 🚫 Поза межами Stage 36

* Production-кластер конкретного хмарного провайдера (EKS/GKE/AKS) — конфігурація аналогічна, деталі — окремо.
* Service mesh/mTLS — Stage 37 (за потреби).
* Повний GitOps-пайплайн з Argo CD — опційно, каркас описаний.
* Автоматичне масштабування БД (Citus/sharding).
* Мультирегіон і disaster recovery рівня active-active.

---

## ✅ Критерії готовності

* [ ] Helm-чарт розгортає всі сервіси, gateway і фронтенд; `helm lint`/`helm template` зелені.
* [ ] PostgreSQL і RabbitMQ працюють як операторні кластери з persistence і бекапами.
* [ ] Ingress + TLS працюють; фронтенд і `/api` доступні за одним доменом.
* [ ] Міграційний Job виконується до старту реплік і безпечний при повторному запуску.
* [ ] Probes, resources, securityContext, PDB, HPA/KEDA налаштовані.
* [ ] NetworkPolicies обмежують трафік; секрети не зберігаються в git.
* [ ] Є runbook релізу/відкату; `helm rollback` перевірений.
* [ ] Smoke-тест у кластері проходить; стек переживає втрату pod-а/ноди.
