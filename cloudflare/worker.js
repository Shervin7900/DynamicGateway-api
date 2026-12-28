/**
 * Cloudflare Worker reverse proxy for DynamicGateway.
 *
 * Configure:
 *   ORIGIN_BASE_URL = https://dynamicgateway-api.ethiodeploy.app
 *   ALLOWED_ORIGIN  = https://dynamicgateway-api.ethiodeploy.app
 *
 * Keep the gateway client/admin keys in the PWA or caller. Do not put provider
 * API keys in this Worker. This proxy does not bypass EthioDeploy's edge proxy;
 * use an EthioDeploy-provided direct origin hostname if one is available.
 */
export default {
  async fetch(request, env) {
    const origin = (env.ORIGIN_BASE_URL || "https://dynamicgateway-api.ethiodeploy.app").replace(/\/$/, "");
    const allowedOrigin = env.ALLOWED_ORIGIN || "https://dynamicgateway-api.ethiodeploy.app";
    const requestOrigin = request.headers.get("Origin") || "";
    const corsOrigin = requestOrigin === allowedOrigin ? allowedOrigin : "";

    const cors = {
      "Access-Control-Allow-Methods": "GET, POST, PUT, PATCH, DELETE, OPTIONS",
      "Access-Control-Allow-Headers": "Authorization, Content-Type, X-Api-Key, X-Admin-Key, x-goog-api-key",
      "Access-Control-Max-Age": "86400",
      "Vary": "Origin"
    };
    if (corsOrigin) cors["Access-Control-Allow-Origin"] = corsOrigin;

    if (request.method === "OPTIONS") {
      return new Response(null, { status: 204, headers: cors });
    }

    const incoming = new URL(request.url);
    const target = new URL(origin);
    target.pathname = incoming.pathname;
    target.search = incoming.search;

    const headers = new Headers(request.headers);
    headers.delete("Host");
    headers.delete("Origin");
    headers.delete("CF-Connecting-IP");
    headers.delete("CF-IPCountry");
    headers.delete("CF-Ray");
    headers.delete("CF-Visitor");

    try {
      const upstream = await fetch(new Request(target.toString(), {
        method: request.method,
        headers,
        body: ["GET", "HEAD"].includes(request.method) ? undefined : request.body,
        redirect: "manual"
      }));

      const responseHeaders = new Headers(upstream.headers);
      for (const [key, value] of Object.entries(cors)) responseHeaders.set(key, value);
      responseHeaders.delete("content-length");
      responseHeaders.delete("content-encoding");
      responseHeaders.delete("transfer-encoding");

      return new Response(upstream.body, {
        status: upstream.status,
        statusText: upstream.statusText,
        headers: responseHeaders
      });
    } catch (error) {
      return Response.json({
        error: "Worker could not reach the configured gateway origin.",
        detail: error instanceof Error ? error.message : String(error)
      }, { status: 502, headers: cors });
    }
  }
};
