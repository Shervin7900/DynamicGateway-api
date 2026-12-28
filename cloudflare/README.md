# Cloudflare Workers proxy

This repository includes a Worker source file at `cloudflare/worker.js`.

## Deploy from the Cloudflare dashboard

1. Open https://dash.cloudflare.com/ and select **Workers & Pages**.
2. Create a Worker named `dynamicgateway-proxy`.
3. Open **Edit code**, replace the starter code with the contents of `cloudflare/worker.js`, and deploy.
4. In Worker **Settings → Variables and Secrets → Variables**, add:
   - `ORIGIN_BASE_URL` = `https://dynamicgateway-api.ethiodeploy.app`
   - `ALLOWED_ORIGIN` = `https://dynamicgateway-api.ethiodeploy.app`
5. Save and redeploy if prompted. Cloudflare will provide a URL ending in `.workers.dev`.

## Connect the PWA

1. Redeploy the latest `main` branch on EthioDeploy so the updated PWA is published.
2. Open the PWA and choose **Settings**.
3. Enter the Worker URL in **Cloudflare Worker URL**, e.g. `https://dynamicgateway-proxy.<your-subdomain>.workers.dev`.
4. Enter the gateway client-key JSON and model alias, then connect.

## Important origin limitation

This Worker forwards to the public EthioDeploy hostname by default. It does not bypass EthioDeploy's own edge proxy. If POST requests still fail with `origin_bad_gateway`, ask EthioDeploy for a direct origin hostname or private service endpoint and set `ORIGIN_BASE_URL` to that address. Do not guess an IP address or expose an internal origin publicly.

The Worker forwards the caller's gateway authorization header. Do not put OpenAI/provider API keys in Worker source code. Keep provider credentials in the gateway's provider configuration and rotate any gateway keys that have been shared publicly.
