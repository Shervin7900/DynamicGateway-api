# Gcore CDN reverse proxy

This directory adds an optional Gcore CDN front door for DynamicGateway. It does not replace or delete the Cloudflare Worker, Cloudflare Tunnel overlay, or Cloudflare documentation.

## Architecture

`Browser / PWA → Gcore CDN → HTTPS origin (EthioDeploy) → DynamicGateway → configured AI provider`

Gcore CDN is configured in the Gcore control plane. The .NET classes in `src/AiGateway/Gcore/` bind the matching application-side settings for operations and the protected `GET /admin/api/edge/gcore` diagnostic endpoint; they do not provision a Gcore resource by themselves.

## Recommended CDN resource settings

Create a **Standard CDN resource** in the Gcore Customer Portal.

- **Gcore-provided hostname:** use `my-site-wxwyz728.gcorecdn.com` if that exact hostname is assigned/available in your Gcore account. Select **Gcore domain** (not **Use your own domain**) when creating it. Gcore-provided hostnames need no DNS record. If the portal has not assigned this hostname, enter the prefix `my-site-wxwyz728` in the Gcore domain field and use the exact hostname Gcore displays.
- **Origin:** `dynamicgateway-api.ethiodeploy.app` (or the direct origin hostname supplied by EthioDeploy, if available).
- **Origin pull protocol:** HTTPS.
- **Host header:** `dynamicgateway-api.ethiodeploy.app` when using the public EthioDeploy hostname. The origin must receive the hostname it expects.
- **Allowed methods:** GET, HEAD, OPTIONS, POST.
- **HTTPS:** use the two-phase Terraform process below. Do not redirect HTTP to HTTPS before the edge certificate is active.
- **Caching:** disable edge caching for the gateway resource. This app serves authenticated API requests, streaming responses, admin data, and health/metrics endpoints. Do not cache `/v1/*`, `/v1beta/*`, `/admin/*`, `/health`, or `/metrics`. If you later want to cache static assets, use a separate explicit path rule and verify that it cannot match API routes.

Gcore documents CDN resources as a mapping from custom hostnames to origin groups, with configurable origin protocol, Host header, caching, and allowed methods. See the official references below.

## Configure with Terraform

The `main.tf` file uses the Gcore Terraform provider v0 configuration documented by Gcore.

1. Install Terraform and create a Gcore API token with the minimum permissions needed to manage CDN resources.
2. Set the token in your shell; do not put it in source control:
   ```bash
   export TF_VAR_gcore_api_token="YOUR_GCORE_API_TOKEN"
   ```
3. Initialize and review:
   ```bash
   cd gcore
   terraform init
   terraform plan -var="cdn_hostname=my-site-wxwyz728.gcorecdn.com"
   ```
4. Apply only after reviewing the plan:
   ```bash
   terraform apply -var="cdn_hostname=my-site-wxwyz728.gcorecdn.com"
   ```
5. For a Gcore-provided hostname, no DNS record is required. Confirm the hostname shown on the resource matches `my-site-wxwyz728.gcorecdn.com`. For a custom domain only, add the exact CNAME record shown by Gcore.
6. For a Gcore-provided hostname, no DNS propagation step is needed. Enable the Gcore-managed edge certificate after confirming the hostname is assigned:
   ```bash
   terraform apply -var="cdn_hostname=my-site-wxwyz728.gcorecdn.com" -var="enable_edge_tls=true"
   ```
7. Wait until Gcore reports the certificate and CDN resource as active. The Terraform outputs show the resource ID and status.

The Terraform example intentionally disables edge caching and allows the HTTP methods required by the gateway. TLS is a deliberate two-stage setup: the first apply creates the CDN resource; the second requests a Gcore-managed certificate and enables HTTPS redirection. Gcore-provided shared hostnames do not require a DNS record. Custom domains require the DNS record shown by Gcore before certificate issuance.

## Connect the PWA

- Redeploy the latest `main` branch on EthioDeploy to publish the updated PWA settings label.
- Open the PWA and select **Settings**.
- If the PWA is served from the Gcore CDN hostname, leave **Edge Proxy / CDN URL** blank; same-origin requests will use Gcore automatically.
- If the PWA is served from another hostname, enter the full Gcore CDN URL in **Edge Proxy / CDN URL**. Configure CORS on the origin/CDN for that PWA hostname as required.
- Keep using your gateway client API key JSON and configured model/agent alias. Provider API keys remain stored in the gateway's protected provider store, not in Gcore.

## Application configuration classes

The `Gcore` section in `src/AiGateway/appsettings.json` is bound to these typed classes:

- `GcoreCdnOptions`
- `GcoreOriginOptions`
- `GcoreCacheOptions`
- `GcoreSecurityOptions`

The feature is disabled by default. Set `Gcore:Enabled` to `true` and update the hostname/origin values for your deployment. These settings are descriptive/diagnostic; the actual CDN resource, DNS, TLS, and cache behavior are configured in Gcore.

The protected diagnostic endpoint is `GET /admin/api/edge/gcore` and requires the normal `X-Admin-Key` authentication.

## Deploy from GitHub Actions

A manual deployment workflow is available at `.github/workflows/deploy-gcore.yml`.

1. In the GitHub repository, open **Settings → Secrets and variables → Actions**.
2. Add a repository secret named `GCORE_API_TOKEN` containing a Gcore API token with CDN management permissions. Do not commit the token or paste it into chat.
3. Open **Actions → deploy-gcore-cdn → Run workflow**.
4. Enter `my-site-wxwyz728.gcorecdn.com` (or the exact Gcore-provided hostname assigned to your account). Keep **Enable edge TLS** off for the first deployment.
5. After the workflow succeeds, confirm the Gcore-provided hostname is shown on the resource. No DNS record is needed for a Gcore-provided hostname. For custom domains, create the CNAME shown by Gcore.
6. For the Gcore-provided hostname, run the workflow again with **Enable edge TLS** on after confirming the resource exists. For custom domains, wait until DNS points to Gcore and has propagated first.

The workflow runs Terraform format/validation/plan/apply. It preserves Terraform state between workflow runs as a private-repository Actions artifact named `gcore-terraform-state` (90-day retention). Treat repository Actions artifacts as sensitive infrastructure data and restrict repository access accordingly. If the artifact expires or is deleted, do not run another apply until the state is restored or the existing CDN resources are imported, to avoid duplicate resources.

This workflow does not change Cloudflare or EthioDeploy settings. It only provisions the Gcore CDN configuration declared in this directory.

## Important limitation

Pointing Gcore at the current public EthioDeploy hostname still sends traffic through EthioDeploy's public edge. It does not bypass a failing EthioDeploy proxy. If chat POST requests still fail, ask EthioDeploy for a direct origin hostname/private service endpoint and use that as the Gcore origin. Do not guess or expose an internal IP address.

## Official Gcore references

- [CDN resource overview](https://docs.gcore.com/cdn/cdn-resources/overview)
- [Manage CDN resources with Terraform](https://docs.gcore.com/cdn/terraform/manage-cdn-via-terraform)
- [Gcore Terraform provider overview and authentication](https://docs.gcore.com/developer-tools/terraform/overview)
- [Gcore troubleshooting: origin Host header and origin protocol](https://support.gcore.com/hc/en-us/articles/16360559584785-Content-unavailability-issues)
