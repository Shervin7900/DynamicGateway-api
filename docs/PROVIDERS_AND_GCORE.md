# Provider keys, AI endpoints, and Gcore

## Where to enter AI provider keys

Open `/admin` on the gateway and authenticate with the configured admin credential. In **Add or update provider**, enter the provider ID, display name, official HTTPS API base URL, protocol (`openai`, `anthropic`, or `gemini`), provider API key, and optional model alias mappings.

Provider keys are encrypted using ASP.NET Core Data Protection before being written to the provider store. Preserve the Data Protection keys volume/path: losing it can make saved provider credentials undecryptable. Never put provider secrets in source control, frontend files, or URLs.

## Common provider examples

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

Confirm the endpoint and model IDs in the provider's current official documentation. OpenAI-compatible does not guarantee that every provider supports both Chat Completions and Responses. The gateway currently forwards supported protocols; it does not translate between them.

## Gcore public ingress

Use Gcore as the only public CDN/reverse-proxy front door:

`Client → https://my-site-wxwyz728.gcorecdn.com → Gcore CDN → direct EthioDeploy origin → DynamicGateway`

The CDN resource must use the direct origin endpoint supplied by EthioDeploy, not the public hostname if that hostname returns a Cloudflare error page. Set the origin Host header to the value EthioDeploy specifies (usually the app's assigned hostname). Use HTTPS origin pulls where supported, keep caching disabled for authenticated API traffic, and allow the gateway's required methods (GET, HEAD, OPTIONS, POST).

## Environment variables

- `Gateway__ClientApiKey`: legacy single client key, if used.
- `Gateway__ClientApiKeys`: JSON object mapping client keys to allowed aliases.
- `Gateway__AdminApiKey`: separate admin API credential.
- `Gateway__ProviderStorePath`: persistent provider-store path.
- `Gateway__DataProtectionPath`: persistent Data Protection key path.
- `AIGATEWAY_BIND`: Docker host bind address when self-hosting with Compose.

Rotate any provider or gateway credentials that have been exposed, then update the runtime environment and restart/redeploy the application.
