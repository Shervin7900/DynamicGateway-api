# Provider keys, AI endpoints, and Cloudflare

## Where to enter AI provider keys

Open `/admin` on your gateway and authenticate with `GATEWAY_ADMIN_API_KEY` (the value supplied as `Gateway__AdminApiKey` in Docker). In **Add or update provider**, enter:

- **Provider ID:** unique internal name, e.g. `openai-main`.
- **Display name:** friendly label.
- **Base URL:** official API root, without a model or endpoint path.
- **Protocol:** the provider's wire protocol: `openai`, `anthropic`, or `gemini`.
- **Provider API key:** the secret issued by that provider.
- **Model aliases:** optional JSON mapping from client-facing model names to upstream model names.

The gateway encrypts provider keys with ASP.NET Core Data Protection before writing them to its provider store. Keep the `gateway-keys` Docker volume: losing it means saved provider keys cannot be decrypted. Do not put provider secrets in source control, README files, URLs, or model-alias JSON.

## Common provider examples

Use the exact base URL and model names shown in the provider's current official documentation and account. These are common starting points; availability and API compatibility depend on your provider account.

| Provider | Protocol | Typical API base URL |
|---|---|---|
| OpenAI | `openai` | `https://api.openai.com` |
| Anthropic | `anthropic` | `https://api.anthropic.com` |
| Google Gemini API | `gemini` | `https://generativelanguage.googleapis.com` |
| OpenRouter | `openai` | `https://openrouter.ai/api` |
| Groq | `openai` | `https://api.groq.com/openai` |
| Together AI | `openai` | `https://api.together.xyz` |
| Mistral | `openai` | `https://api.mistral.ai` |
| DeepSeek | `openai` | `https://api.deepseek.com` |

OpenAI-compatible means the upstream must support the specific route the client uses (Chat Completions or Responses); it does not guarantee every vendor supports both. Anthropic and Gemini require their matching protocol. This gateway currently forwards protocols; it does not translate between them.

Example model aliases JSON:

```json
{
  "my-fast-model": "provider-model-id",
  "my-reasoning-model": "another-provider-model-id"
}
```

The current provider store selects providers by protocol and model alias. It is not yet a multi-provider load balancer or failover policy. Avoid creating overlapping provider entries with empty alias maps for the same protocol unless you understand the selection order.

## Cloudflare Tunnel

The recommended pattern is to keep the gateway's host port private and publish it through a Cloudflare Tunnel. Create a tunnel in the Cloudflare Zero Trust dashboard, copy its token, and store it only in the local `.env` file:

```dotenv
CLOUDFLARE_TUNNEL_TOKEN=paste-your-tunnel-token-here
```

Then start the tunnel overlay:

```bash
docker compose -f docker-compose.yml -f docker-compose.cloudflare.yml up -d --build
```

In the Cloudflare dashboard, add a public hostname such as `ai.example.com` and route it to the internal service `http://aigateway:8080`. The tunnel container shares the Compose network with the gateway, so do not use `localhost` as the origin address.

Before making the hostname available, create a Cloudflare Access application/policy for the hostname and restrict who can reach it. The gateway's client API key is still required for API calls. Do not expose the admin interface to the public internet without an Access policy; use a separate protected admin hostname or restrict admin access by policy/network. Keep Grafana, Prometheus, and Seq private unless you deliberately configure separate Access-protected hostnames.

You can omit the Cloudflare overlay entirely when using a different reverse proxy or running locally. Never commit `.env` or share the tunnel token.

## Environment variables

- `GATEWAY_CLIENT_API_KEY`: key clients send to the gateway.
- `GATEWAY_ADMIN_API_KEY`: admin API credential used by the dashboard.
- `GRAFANA_ADMIN_USER` / `GRAFANA_ADMIN_PASSWORD`: Grafana login.
- `CLOUDFLARE_TUNNEL_TOKEN`: optional tunnel credential, only used with the overlay compose file.
- `AIGATEWAY_BIND`: host bind address for the gateway port; use `127.0.0.1` when only a local reverse proxy should reach it.

Changing an environment secret requires restarting the affected service. Rotate provider keys in their issuing provider console as well as updating them in the gateway dashboard.
