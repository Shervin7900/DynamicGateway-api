/**
 * OPTIONAL Cloudflare Worker compatibility proxy.
 *
 * This Worker is not part of the default deployment and is not used by the
 * Gcore Terraform/GitHub Actions integration. If deliberately deployed, it
 * forwards traffic TO Gcore; it never connects directly to EthioDeploy.
 */
export default {
  async fetch(request, env) {
    const configured = env.GCORE_ORIGIN_URL || "https://my-site-wxwyz728.gcorecdn.com";
    const target = new URL(request.url);
    const gcore = new URL(configured);

    target.protocol = gcore.protocol;
    target.hostname = gcore.hostname;
    target.port = gcore.port;
    target.username = "";
    target.password = "";

    const headers = new Headers(request.headers);
    headers.set("X-Forwarded-Host", new URL(request.url).host);
    headers.set("X-Forwarded-Proto", new URL(request.url).protocol.slice(0, -1));

    const upstreamRequest = new Request(target.toString(), request);
    const forwardedRequest = new Request(upstreamRequest, { headers });
    return fetch(forwardedRequest);
  }
};
