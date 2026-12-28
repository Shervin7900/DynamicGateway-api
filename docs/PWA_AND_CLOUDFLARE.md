# DynamicGateway Chat PWA and Cloudflare

The repository now serves an installable chat PWA from the same origin as the gateway. Open the project URL at `/`; the admin console remains at `/admin`.

## Use the PWA

1. Wait for the latest GitHub deployment to finish.
2. Open the app's HTTPS URL and use Settings.
3. Enter the gateway's **client** key (the `Gateway:ClientApiKey` runtime setting) and a model ID or alias that is configured for an enabled provider.
4. Start a chat. The UI streams OpenAI Chat Completions responses from `POST /v1/chat/completions`.
5. Install it from the browser's Install app / Add to Home Screen menu.

The PWA stores conversation text in the browser's local storage. The gateway key is held only in page memory; it is not written to local storage or the service-worker cache, and it is cleared when the tab reloads or closes. The offline service worker caches only the app shell; model requests require a network connection. Do not use a shared or public device for private conversations.

This first version is a chat client for models configured in this gateway. It does not create autonomous agents or discover provider model lists automatically. Enter the model ID or alias exactly as configured in the Admin console.

## Multiple agent API keys

Use one environment variable for as many agent keys as you need: `Gateway__ClientApiKeys`.
Its value must be a JSON object whose property names are client API keys and whose values are arrays of permitted model IDs/aliases.

Example value (replace every sample secret and alias):
```json
{
  "dg_agent_a_REPLACE_WITH_RANDOM_SECRET": ["coding-agent", "gpt-4o"],
  "dg_agent_b_REPLACE_WITH_RANDOM_SECRET": ["research-agent"],
  "dg_shared_REPLACE_WITH_RANDOM_SECRET": ["*"]
}
```

In EthioDeploy, create **one** environment variable named `Gateway__ClientApiKeys` and paste the complete JSON object as its value. When you add an agent, add another property to this same JSON value and redeploy; you do not need another environment variable. Each restricted key can call only the listed model IDs/aliases. The wildcard `["*"]` grants that key access to all models, so use it only when intended.

The PWA continues to use the same Settings fields: paste the key belonging to the agent and enter that agent's permitted model/alias. The gateway returns HTTP 403 if a key tries to use a model outside its allow-list. Existing deployments using only `Gateway__ClientApiKey` continue to work as a single unrestricted legacy key. You can keep that legacy key while migrating, then remove it after confirming the new keys work.

Keep the JSON value private. Do not commit real keys to GitHub or place them in frontend files.

## Put the EthioDeploy app behind Cloudflare

The app is already served over HTTPS by EthioDeploy. For this hosted deployment, the simplest Cloudflare arrangement is to attach a custom hostname to the EthioDeploy project and then protect that hostname with Cloudflare Access. You do not need to run a second `cloudflared` container just to reach an app that is already publicly reachable.

1. In EthioDeploy, open the project's **Settings → Domains** and add a hostname you control, such as `chat.example.com`. Follow the DNS records and TXT verification values shown in the dashboard. EthioDeploy's current custom-domain guidance uses a CNAME for a subdomain to `cname.ethiodeploy.app` plus a TXT ownership record; follow the exact values displayed for this project.
2. In Cloudflare DNS, make sure the hostname's web record is proxied (orange cloud) once EthioDeploy has verified it and issued HTTPS.
3. In Cloudflare Zero Trust, go to **Access → Applications → Add an application → Self-hosted**. Add the hostname, create an **Allow** policy restricted to your email address (or chosen identity group), choose an identity provider, and save.
4. Test in a private browser window. You should be asked to authenticate with Cloudflare Access before the PWA loads. The same Access session protects the same-origin chat API calls.
5. If your EthioDeploy project exposes a setting to accept traffic only through Cloudflare, enable it only after the custom hostname is proxied and verified. Keep the original platform URL private or otherwise protected if you do not want it to remain a direct route to the app.

Cloudflare Access is an additional front-door identity check; the gateway client API key remains required for model requests. Keep the client key private. The Admin API key is separate and should never be entered in the chat PWA.

## When to use Cloudflare Tunnel

A Tunnel is useful when the origin is private or cannot accept inbound public traffic. Run `cloudflared` on a machine/container that can reach the origin, create a published application route to the origin's HTTP service, and attach a Cloudflare Access policy. The repository's `docker-compose.cloudflare.yml` is an optional overlay for a self-hosted Docker Compose deployment; EthioDeploy runs the web project as its own service, so that compose overlay is not automatically started by the EthioDeploy deployment.

Official references:
- [Cloudflare: publish a self-hosted application](https://developers.cloudflare.com/cloudflare-one/access-controls/applications/http-apps/self-hosted-public-app/)
- [Cloudflare: choose an application type](https://developers.cloudflare.com/cloudflare-one/access-controls/applications/choose-application-type/)
- [EthioDeploy: custom domains](https://ethiodeploy.com/docs/domain-purchasing)
