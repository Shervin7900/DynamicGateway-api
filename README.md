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

## Telegram AI bot

The app includes a Telegram bot that uses the same configured AI providers as the gateway. It supports OpenAI-compatible, Anthropic Messages, and Gemini providers; short per-user conversation context; model selection; persistent English/Persian preferences; a reply keyboard; group chats; and a Telegram connectivity endpoint at `/health/telegram`.

1. Create a bot with [@BotFather](https://t.me/BotFather) and copy its token into the private hosting environment variable `TELEGRAM_BOT_TOKEN`.
2. Deploy once, open a private chat with your bot, and send `/chatid`. Add the returned ID to `TELEGRAM_CHAT_ID` in EthioDeploy, then redeploy.
3. In the gateway admin dashboard, configure an enabled provider and a model alias. Set `TELEGRAM_DEFAULT_MODEL` to that alias. Alternatively, use `/models` and `/model MODEL_ALIAS` in Telegram.
4. Send `/start`, then send a normal text message to chat with the selected model. Use `/clear` to clear the current conversation context.

For a group, add the bot, send `/chatid`, and set the returned ID as `TELEGRAM_PUBLIC_CHAT_ID`. Telegram privacy mode allows slash commands; disable privacy in BotFather only if you want the bot to receive ordinary group messages. The bot accepts messages only from the configured private/group chat IDs; keep the token and chat IDs private. Preferences are persisted beside the provider store, so keep the existing `/app/data` volume mounted.

Useful commands: `/start`, `/help`, `/chatid`, `/status`, `/models`, `/model MODEL_ALIAS`, `/language`, `/clear`, and `/website`.

## PWA chat app

An installable browser chat app is served from `/`. See [docs/PWA_AND_GCORE.md](docs/PWA_AND_GCORE.md) for setup, model selection, and Gcore routing.

## Client compatibility
See [docs/CLIENTS.md](docs/CLIENTS.md). In short: Claude Code requires Anthropic Messages semantics; Codex custom providers should use Responses API; Gemini CLI compatibility depends on documented custom-endpoint support in the installed version; Antigravity is not claimed as compatible without an official documented integration.

## Monitoring and logging

The Docker Compose stack also starts Prometheus, Grafana, Seq, and Vector. Prometheus scrapes `/metrics`; Grafana includes a provisioned overview dashboard; Vector forwards Docker container logs to Seq. See [docs/OBSERVABILITY.md](docs/OBSERVABILITY.md). Start the full stack with `cp .env.example .env`, edit the secrets, then `docker compose up -d --build`.

## Gcore CDN

Gcore is the only configured public CDN/reverse-proxy integration. Provider examples, model aliases, secret handling, and Gcore routing are documented in [docs/PROVIDERS_AND_GCORE.md](docs/PROVIDERS_AND_GCORE.md). PWA setup and same-origin CDN usage are documented in [docs/PWA_AND_GCORE.md](docs/PWA_AND_GCORE.md). Gcore CDN provisioning, HTTPS, cache bypass, and Terraform automation are documented in [gcore/README.md](gcore/README.md).

The intended public route is `Browser → Gcore CDN → direct EthioDeploy origin → DynamicGateway`. The Cloudflare-fronted `dynamicgateway-api.ethiodeploy.app` URL must not be used as the Gcore origin; obtain the direct origin hostname/IP and required Host header from EthioDeploy first. No Cloudflare Worker, proxy, tunnel, or DNS integration is included or required. The app is not considered live through Gcore until the direct origin is configured and verified.

## Security and operations
Read [docs/SECURITY.md](docs/SECURITY.md) and [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) before deployment. This is a starter implementation, not yet a hardened multi-tenant billing gateway. It has no durable usage ledger, per-user quotas, cross-protocol translation, or production rate-limiting policy. Validate provider eligibility and terms; this gateway does not bypass them.

## API routes
- `POST /v1/chat/completions`
- `POST /v1/responses`
- `POST /v1/messages`
- `POST /v1beta/models/{model}:generateContent` (and matching streamGenerateContent path)

All client routes require a gateway key as Bearer auth or `X-Api-Key`. Admin API routes require `X-Admin-Key`.
