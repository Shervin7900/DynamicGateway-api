# Optional Cloudflare compatibility configuration

Cloudflare is **optional** in this repository. It is not part of the default deployment, Docker Compose stack, or Gcore GitHub Actions/Terraform integration.

## Default and recommended route

Use Gcore directly:

`Browser / PWA → Gcore CDN → direct EthioDeploy origin → DynamicGateway`

Open `https://my-site-wxwyz728.gcorecdn.com` in the PWA. Leave **Edge Proxy / CDN URL** blank. Gcore provisioning remains managed by `.github/workflows/deploy-gcore.yml` and `gcore/main.tf`.

## Optional Cloudflare Worker wrapper

The Worker in `worker.js` is provided only for users who intentionally want a Cloudflare hostname as an additional compatibility/front-door layer. It forwards requests to the Gcore hostname; it does **not** target EthioDeploy directly and does not replace Gcore.

1. Install Wrangler and authenticate with your Cloudflare account.
2. Review `wrangler.toml`; set `GCORE_ORIGIN_URL` to your active Gcore CDN hostname.
3. From this directory, deploy with `wrangler deploy`.
4. Configure a Worker route/custom hostname only if you explicitly want Cloudflare in front of Gcore.

Do not configure the Worker URL in the PWA when using the recommended direct-Gcore route. The Worker is not deployed automatically by GitHub Actions and is not referenced by the default app deployment.

## Important distinction

This optional Worker is a separate Cloudflare product configuration. It is not the EthioDeploy origin, does not fix an unhealthy EthioDeploy origin, and does not make the Gcore integration depend on Cloudflare. Keep Gcore as the configured CDN origin path and verify the direct EthioDeploy origin independently.
