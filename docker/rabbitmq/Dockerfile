# Stage 32 Крок 5: minimal RabbitMQ image wrapper — enables the bundled
# rabbitmq_prometheus plugin at build time so the queue-length/DLQ metrics
# endpoint (port 15692, internal only) is available on ANY volume tag, while
# keeping the official entrypoint (gosu drop to the rabbitmq user, volume
# chown normalization) intact. Without this wrapper the plugin enablement
# depends on the floating base tag or on a root-level compose command override.
FROM rabbitmq:4-management-alpine

RUN rabbitmq-plugins enable --offline rabbitmq_prometheus
