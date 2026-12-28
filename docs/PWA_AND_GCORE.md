# DynamicGateway PWA and Gcore CDN

The installable chat PWA is served from the same origin as the gateway at `/`; the admin console is at `/admin`.

## Use the PWA

1. Deploy the latest `main` branch on EthioDeploy.
2. Open the Gcore CDN hostname: `https://my-site-wxwyz728.gcorecdn.com`.
3. Open Settings, enter a gateway client API key JSON object and the model/agent alias permitted for that key.
4. Start a chat. The app sends requests to `/v1/chat/completions` on the same origin, so when the PWA is loaded through Gcore, API calls also go through Gcore. Leave **Edge Proxy / CDN URL** blank.
5. Install it from the browser's Install app / Add to Home Screen menu.

The PWA stores conversation text in browser local storage. Gateway keys are held only in page memory and are cleared when the tab reloads or closes. The service worker caches only the app shell; model requests require a network connection.

## Multiple agent API keys

Use the `Gateway__ClientApiKeys` environment variable. Its value is a JSON object whose property names are client API keys and whose values are arrays of permitted model IDs/aliases.

```json
{
  "dg_agent_a_REPLACE_WITH_RANDOM_SECRET": ["coding-agent", "gpt-4o"],
  "dg_agent_b_REPLACE_WITH_RANDOM_SECRET": ["research-agent"]
}
```

Set the complete JSON object as one EthioDeploy environment variable. The wildcard `["*"]` grants unrestricted model access and should be used only when intended. Keep all real keys private and never commit them to GitHub or frontend files.

## Gcore routing

The intended public route is:

`Browser / PWA → Gcore CDN → direct EthioDeploy origin → DynamicGateway`

The PWA should be opened using the Gcore hostname for same-origin requests to use Gcore. Leave the optional Edge Proxy / CDN URL blank. An optional Cloudflare Worker wrapper is documented in `cloudflare/README.md`; if deliberately deployed, it must forward to Gcore. It is not used by the default deployment or Gcore integration.

**Important:** the old public origin `dynamicgateway-api.ethiodeploy.app` currently returns a Cloudflare `origin_bad_gateway` response when Gcore fetches it. That means it is not a direct origin. Ask EthioDeploy support for the direct, publicly reachable origin hostname or IP for this deployment, and the required Host header. Use that endpoint as the Gcore origin. Do not guess an IP or use the public Cloudflare-fronted hostname as the origin.

The gateway's API key authentication remains enabled. Gcore is a CDN/reverse proxy, not an identity provider. Keep admin and monitoring endpoints appropriately restricted.
