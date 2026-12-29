const json = (value, status = 200, extraHeaders = {}) =>
  new Response(JSON.stringify(value), {
    status,
    headers: {
      "content-type": "application/json; charset=utf-8",
      "cache-control": "no-store",
      ...extraHeaders,
    },
  });

export async function handle(request) {
  const url = new URL(request.url);
  const method = request.method.toUpperCase();

  if (method === "OPTIONS") {
    return new Response(null, {
      status: 204,
      headers: {
        "access-control-allow-origin": "*",
        "access-control-allow-methods": "GET,POST,OPTIONS",
        "access-control-allow-headers": "authorization,content-type",
        "access-control-max-age": "600",
        "cache-control": "no-store",
      },
    });
  }

  if (method === "GET" && (url.pathname === "/" || url.pathname === "/health")) {
    return json({
      name: "DynamicGateway",
      runtime: "gcore-fastedge",
      status: "ok",
      mode: "edge-scaffold",
      ai_proxy: "not_configured",
    }, 200, { "access-control-allow-origin": "*" });
  }

  if (method === "GET" && url.pathname === "/v1/models") {
    return json({
      object: "list",
      data: [],
      note: "No provider is configured in this FastEdge build yet.",
    }, 200, { "access-control-allow-origin": "*" });
  }

  if (
    method === "POST" &&
    ["/v1/chat/completions", "/v1/responses", "/v1/messages"].includes(url.pathname)
  ) {
    return json({
      error: {
        type: "configuration_error",
        message: "The FastEdge runtime is deployed without a provider adapter. Configure a Gcore FastEdge secret and provider adapter before sending AI requests.",
      },
    }, 503, { "access-control-allow-origin": "*" });
  }

  return json({ error: { type: "not_found", message: "Route not found." } }, 404, {
    "access-control-allow-origin": "*",
  });
}

if (typeof addEventListener === "function") {
  addEventListener("fetch", (event) => {
    event.respondWith(
      handle(event.request).catch(() =>
        json({ error: { type: "internal_error", message: "Request failed." } }, 500)
      )
    );
  });
}
