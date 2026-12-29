# DynamicGateway — Gcore FastEdge + CDN

This is the Gcore-native edge build of DynamicGateway. It runs as a **Modern HTTP (WASI P2) FastEdge application** and serves the existing PWA from assets embedded in the WebAssembly binary. The Gcore CDN can use the FastEdge HTTP application as its origin. No non-Gcore host is required for this deployment model.

## Included

- Existing PWA: `/`, `/index.html`, `/manifest.webmanifest`, `/sw.js`, and `/icon.svg`.
- `GET /health`: runtime/provider configuration health.
- `GET /v1/models`: configured model IDs from `GATEWAY_MODELS`.
- OpenAI-compatible `POST /v1/chat/completions` and `POST /v1/responses`.
- Anthropic `POST /v1/messages` and `POST /v1/messages/count_tokens`.
- Gemini `POST /v1beta/models/{model}:generateContent` and `streamGenerateContent`.
- Upstream response bodies are passed through as streams; SSE is not buffered by the application.

This is a **single-key-per-provider edge gateway**, not a feature-complete port of the ASP.NET app. The old local JSON provider store, provider admin UI/API, per-provider model aliases, usage dashboard, and per-client model policies are not included. Configure provider credentials in Gcore FastEdge instead.

## Configure secrets in Gcore

Create a Modern HTTP application in the Gcore FastEdge portal from the built WASM binary. In the application's Environment variables / Secrets settings, define these names. Store sensitive values as Gcore application secrets, not plain variables.

| Name | Required | Purpose |
| --- | --- | --- |
| `GATEWAY_CLIENT_API_KEY` | Yes | Client key accepted as Bearer, `x-api-key`, or `x-goog-api-key` |
| `OPENAI_API_KEY` | Optional | OpenAI-compatible upstream key |
| `OPENAI_BASE_URL` | Optional | HTTPS host/base URL; defaults to `https://api.openai.com` |
| `ANTHROPIC_API_KEY` | Optional | Anthropic upstream key |
| `ANTHROPIC_BASE_URL` | Optional | HTTPS host/base URL; defaults to `https://api.anthropic.com` |
| `GEMINI_API_KEY` | Optional | Gemini upstream key |
| `GEMINI_BASE_URL` | Optional | HTTPS host; defaults to `https://generativelanguage.googleapis.com` |
| `GATEWAY_MODELS` | Optional | Comma-separated model IDs returned by `GET /v1/models` |

The app reads values with the official SDK `getEnv()` binding. Never put API keys in source code, GitHub commits, PWA JavaScript, or the WASM binary.

## Build and test

Requires Node.js 22+.

```sh
cd fastedge
npm install
npm test
npm run build
```

The build generates the PWA asset manifest and produces `dist/dynamicgateway.wasm`. Upload it as a **Modern HTTP / WASI P2** application.

## Request examples

```sh
curl https://YOUR-FASTEDGE-APP/health

curl https://YOUR-FASTEDGE-APP/v1/chat/completions \
  -H "Authorization: Bearer $GATEWAY_CLIENT_API_KEY" \
  -H "Content-Type: application/json" \
  -d '{"model":"gpt-4.1-mini","messages":[{"role":"user","content":"Hello"}],"stream":true}'
```

Use the same gateway key for the PWA's API-key setting. The app never forwards the client key upstream; it replaces it with the provider key configured in FastEdge Secrets.

## Operational limits and safety

- Request bodies are buffered and limited to 4 MiB. Responses are returned as a stream.
- Provider base URLs must use HTTPS. Redirects are not followed.
- All API responses use `Cache-Control: no-store`; do not cache AI API paths in the CDN.
- CORS currently allows any origin. Restrict it in code before exposing a private deployment to browsers.
- The PAYG plan allows 1 second of wall-clock execution per call and 128 MiB memory. Some accounts still on the legacy Free plan have a 100 ms runtime. A platform execution cap can terminate a slow upstream call or a long SSE stream even though this handler streams the response body. This is therefore suitable for short/fast responses and edge routing, **not a guarantee of reliable long-form AI chat or streaming**.
- The app does not implement per-client rate limiting, persistent provider management, usage analytics, or admin endpoints.
- Do not route production traffic to it until it has been built, deployed, and tested against the actual FastEdge account and provider credentials.

## CDN wiring

Use the deployed FastEdge HTTP app as the Gcore CDN origin for the PWA/API hostname. Keep API paths uncached (the app returns `no-store`). Cache only static PWA assets if desired. Do not point the CDN at EthioDeploy, Cloud Run, Cloudflare, a VPS, or another non-Gcore origin.

The existing Terraform in `../gcore` still describes the previous origin configuration and must not be applied unchanged for this edge-only architecture. Updating a live CDN resource requires your Gcore account access and a reviewed origin change.

## Official Gcore references

- [FastEdge JavaScript setup](https://gcore.mintlify.app/fastedge/getting-started/setup-javascript)
- [FastEdge JavaScript environment variables](https://g-core.github.io/FastEdge-sdk-js/reference/fastedge/env/)
- [FastEdge Secrets Manager](https://docs.gcore.com/fastedge/secrets-manager/manage-secrets)
- [Create and manage FastEdge applications](https://docs.gcore.com/fastedge/getting-started/create-fastedge-apps)
- [Gcore CDN + FastEdge integration](https://docs.gcore.com/cdn/integrations/integrate-cdn-with-fastedge)
- [FastEdge packages and execution limits](https://docs.gcore.com/fastedge/fastedge-packages)
