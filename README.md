# AiGateway — Hybrid Edition

A self-hosted .NET 10 API gateway for routing supported AI client protocols to provider APIs using credentials you are authorized to use.

## Included
- OpenAI-compatible Chat Completions and Responses pass-through routes.
- Anthropic Messages pass-through route for compatible clients such as Claude Code.
- Gemini REST generateContent route for clients that officially support custom API endpoints.
- Admin dashboard for provider registration and basic in-memory usage telemetry.
- Provider API key encryption at rest using ASP.NET Core Data Protection.
- Docker deployment with persistent provider-store and Data Protection volumes.
- Model aliases, multiple per-agent client API keys via one JSON environment variable, and separate admin authentication.

## Quick start (Docker)
1. Copy `.env.example` to `.env` and replace all placeholder secrets with unique long random values, including the gateway client, admin, and Grafana credentials.
2. Run `docker compose up --build -d`.
3. Open `http://localhost:8080/admin`; enter the admin secret.
4. Add a provider using its official API base URL, protocol, and authorized API key.
5. Configure your client to use `http://localhost:8080` and the gateway client key.

For local development, install the .NET 10 SDK and run:
```bash
dotnet run --project src/AiGateway
```
Development defaults are intentionally marked as development-only. Never use them in production.

## PWA chat app

An installable browser chat app is served from `/`. See [docs/PWA_AND_CLOUDFLARE.md](docs/PWA_AND_CLOUDFLARE.md) for setup, model selection, and Cloudflare Access guidance.

## Client compatibility
See [docs/CLIENTS.md](docs/CLIENTS.md). In short: Claude Code requires Anthropic Messages semantics; Codex custom providers should use Responses API; Gemini CLI compatibility depends on documented custom-endpoint support in the installed version; Antigravity is not claimed as compatible without an official documented integration.

## Monitoring and logging

The Docker Compose stack also starts Prometheus, Grafana, Seq, and Vector. Prometheus scrapes `/metrics`; Grafana includes a provisioned overview dashboard; Vector forwards Docker container logs to Seq. See [docs/OBSERVABILITY.md](docs/OBSERVABILITY.md). Start the full stack with `cp .env.example .env`, edit the secrets, then `docker compose up -d --build`.

## Gcore CDN and Cloudflare

Add and encrypt provider API keys in the Admin dashboard at `/admin`; configure OpenAI-compatible, Anthropic, and Gemini upstreams there. Provider examples, model aliases, secret handling, and the optional Cloudflare Tunnel setup are documented in [docs/PROVIDERS_AND_CLOUDFLARE.md](docs/PROVIDERS_AND_CLOUDFLARE.md). Gcore CDN reverse-proxy configuration, safe API cache rules, typed .NET options, and a Terraform example are documented in [gcore/README.md](gcore/README.md). For Cloudflare Tunnel, set `CLOUDFLARE_TUNNEL_TOKEN` in your local `.env` and start with `docker compose -f docker-compose.yml -f docker-compose.cloudflare.yml up -d --build`. Protect the hostname (especially `/admin`) with Cloudflare Access.

## Security and operations
Read [docs/SECURITY.md](docs/SECURITY.md) and [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) before deployment. This is a starter implementation, not yet a hardened multi-tenant billing gateway. It has no durable usage ledger, per-user quotas, cross-protocol translation, or production rate-limiting policy. Validate provider eligibility and terms; this gateway does not bypass them.

## API routes
- `POST /v1/chat/completions`
- `POST /v1/responses`
- `POST /v1/messages`
- `POST /v1beta/models/{model}:generateContent` (and matching streamGenerateContent path)

All client routes require a gateway key as Bearer auth or `X-Api-Key`. Admin API routes require `X-Admin-Key`.
