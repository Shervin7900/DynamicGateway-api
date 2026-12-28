# Observability stack

The Compose stack includes:

- **Prometheus** at http://localhost:9090, scraping the gateway's `/metrics` endpoint every 15 seconds.
- **Grafana** at http://localhost:3000, provisioned with Prometheus as its default data source and an AiGateway overview dashboard.
- **Seq** at http://localhost:8081, with CLEF ingestion on port 5341.
- **Vector**, which reads Docker container logs and forwards newline-delimited CLEF events to Seq.

## Start

```bash
cp .env.example .env
# Edit .env and set unique, strong secrets.
docker compose up -d --build
docker compose ps
```

## Security

Grafana, Prometheus, and Seq ports bind to loopback by default. Put them behind an authenticated reverse proxy if remote access is required. The gateway port is configurable with `AIGATEWAY_BIND`; do not expose it publicly without TLS, rate limiting, and network controls.

Vector requires access to the Docker socket. Although the socket is mounted read-only, Docker API access is privileged; restrict host access to the Vector container.

Persistent named volumes hold metrics, logs, provider configuration, and Data Protection keys. Back up the `gateway-keys` volume: losing those keys prevents decrypting saved provider credentials.

The gateway's existing recent-usage endpoint is in-memory; this observability stack is not a durable billing ledger.
