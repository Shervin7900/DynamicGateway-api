# FastEdge migration assessment

## Decision

A direct, full replacement of the current DynamicGateway backend with Gcore FastEdge is **not production-feasible under the currently published FastEdge runtime limits**.

The existing service is not just a static site or a short edge function. It is a long-lived AI API gateway that forwards chat-completion requests to external model providers and streams their responses back to clients.

FastEdge is a WebAssembly edge runtime for short request/response logic. Gcore's current AI App Deployment page documents a per-call limit of **1 second and 128 MB**, and explicitly says time spent waiting for the database or another API counts toward that one-second limit. A normal model-provider request can exceed that limit before the model has generated its response. This makes FastEdge unsuitable as the sole runtime for the existing chat proxy and streaming endpoints.

References:
- https://gcore.com/fastedge/deploy
- https://docs.gcore.com/fastedge
- https://gcore.mintlify.app/fastedge/getting-started/setup-javascript

## Repository inventory inspected

Current default branch: `main`

Application:
- .NET 10 ASP.NET Core app: `src/AiGateway/Program.cs`
- Protocol-preserving upstream proxy: `src/AiGateway/GatewayProxy.cs`
- Provider registry and encrypted provider API keys: `src/AiGateway/ProviderStore.cs`
- Browser chat PWA: `src/AiGateway/wwwroot/index.html`
- Provider admin UI: `src/AiGateway/wwwroot/admin.html`
- Current build workflow: `.github/workflows/build.yml`
- Current Gcore CDN configuration: `gcore/main.tf` and `gcore/README.md`

Current API surface:
- `GET /` — PWA
- `GET /health` — health check
- `GET /admin` — provider administration UI
- `GET/POST/DELETE /admin/api/providers...` — provider registry management
- `GET /admin/api/usage` — in-memory usage telemetry
- `GET /admin/api/edge/gcore` — Gcore configuration diagnostics
- `POST /v1/chat/completions` — OpenAI Chat Completions proxy
- `POST /v1/responses` — OpenAI Responses proxy
- `POST /v1/messages` — Anthropic Messages proxy
- `GET/POST /v1beta/models/{...}` — Gemini REST proxy

## Feature-by-feature compatibility

| Existing feature | FastEdge suitability | Notes |
|---|---|---|
| Static PWA files | Good | Can be packaged as FastEdge assets or served separately. |
| Health and lightweight metadata | Good | Suitable short request/response handlers. |
| API-key validation | Good with caveats | Could validate keys or signed tokens at the edge. |
| Provider registry | Needs redesign | Current JSON file store is not suitable for an ephemeral Wasm instance. |
| Encrypted provider credentials | Needs redesign | Use Gcore Secrets for deployment secrets; provider records require a persistent data store. |
| Admin CRUD | Possible only with persistent storage | Must be redesigned around a supported database/API. |
| OpenAI/Anthropic/Gemini chat proxy | Not suitable as sole runtime | External upstream wait time counts toward the published one-second execution limit. |
| Streaming model responses | Not suitable as sole runtime | Existing proxy streams potentially long-running upstream responses. |
| In-memory usage telemetry | Not durable | Would be lost between instances/restarts and cannot be billing-grade. |
| ASP.NET Data Protection files | Not portable as-is | Current filesystem key persistence must be replaced. |

## Recommended architecture

Do not remove the .NET backend until a compatible long-running compute runtime is available.

The safe use of FastEdge in this project is an optional edge layer for:
- lightweight request authentication and access checks;
- request validation and routing;
- redirects and small response transformations;
- static asset delivery where appropriate.

The actual AI chat completion and streaming work should remain on a runtime that supports long-lived outbound HTTP requests and response streaming. Gcore CDN can remain the public delivery layer.

## Work required for a true backend port

A future port would require, at minimum:
1. Reimplement every route in JavaScript/TypeScript or Rust using the FastEdge SDK and WebAssembly target.
2. Replace the file-based provider registry with a durable database.
3. Replace ASP.NET Data Protection with a compatible encryption/key-management design.
4. Move provider credentials into a secure secret store and define how dynamic provider credentials are provisioned.
5. Rebuild admin authentication, provider CRUD, model alias matching, and API-key policies.
6. Preserve request/response headers, error semantics, cancellation, and SSE streaming behavior.
7. Replace in-memory telemetry with durable usage records.
8. Add integration tests against mock OpenAI, Anthropic, and Gemini endpoints.
9. Validate execution limits against real provider response times before any traffic cutover.

Even after this work, the published one-second execution limit remains a blocker for general AI chat proxying. Do not deploy a FastEdge-only replacement for production chat traffic unless Gcore confirms a runtime/plan that supports the required request duration and streaming semantics.

## Safety / cutover

- Keep the current `.NET` app and existing Gcore CDN configuration unchanged.
- Do not switch DNS, CDN origins, or the production PWA to an incomplete FastEdge app.
- Do not place API keys in source control, URLs, frontend code, or chat messages.
- The Gcore API base for this account is the default `https://api.gcore.com`; no `GCORE_API_BASE` override is needed.
- FastEdge MCP deployment tools are not connected in this ChatGPT session, so no Gcore account changes or deployments have been made.
