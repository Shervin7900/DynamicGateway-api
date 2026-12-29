const JSON_HEADERS = {
  "content-type": "application/json; charset=utf-8",
  "cache-control": "no-store",
  "access-control-allow-origin": "*",
  "vary": "origin",
};

const ROUTES = {
  openai: new Set(["/v1/chat/completions", "/v1/responses", "/v1/models"]),
  anthropic: new Set(["/v1/messages", "/v1/messages/count_tokens"]),
};

function env(name) {
  // FastEdge app environment values and Secret parameters are configured in the
  // Gcore application settings. Never embed provider credentials in the binary.
  return globalThis.process?.env?.[name] ?? "";
}

function json(value, status = 200, headers = {}) {
  return new Response(JSON.stringify(value), {
    status,
    headers: { ...JSON_HEADERS, ...headers },
  });
}

function safeProviderBase(value, fallback) {
  const raw = value || fallback;
  let parsed;
  try { parsed = new URL(raw); } catch { return null; }
  if (parsed.protocol !== "https:" || parsed.username || parsed.password) return null;
  return parsed.toString().replace(/\/$/u, "");
}

function isAuthorized(request) {
  const expected = env("GATEWAY_CLIENT_API_KEY");
  if (!expected) return false;
  const bearer = request.headers.get("authorization") || "";
  const supplied = request.headers.get("x-api-key") ||
    request.headers.get("x-goog-api-key") ||
    (bearer.toLowerCase().startsWith("bearer ") ? bearer.slice(7).trim() : "");
  return supplied.length === expected.length &&
    supplied === expected;
}

function corsPreflight() {
  return new Response(null, {
    status: 204,
    headers: {
      "access-control-allow-origin": "*",
      "access-control-allow-methods": "GET,POST,OPTIONS",
      "access-control-allow-headers": "authorization,content-type,x-api-key,x-goog-api-key,anthropic-version,anthropic-beta",
      "access-control-max-age": "600",
      "cache-control": "no-store",
    },
  });
}

function upstreamHeaders(request, protocol, apiKey) {
  const headers = new Headers();
  for (const [key, value] of request.headers) {
    const lower = key.toLowerCase();
    if ([
      "host", "authorization", "x-api-key", "x-goog-api-key",
      "content-length", "connection", "transfer-encoding",
      "accept-encoding", "origin", "referer",
    ].includes(lower) || lower.startsWith("cf-") || lower.startsWith("x-forwarded-")) continue;
    headers.set(key, value);
  }

  if (protocol === "openai") headers.set("authorization", `Bearer ${apiKey}`);
  if (protocol === "anthropic") {
    headers.set("x-api-key", apiKey);
    if (!headers.has("anthropic-version")) headers.set("anthropic-version", "2023-06-01");
  }
  return headers;
}

async function proxy(request, url, protocol, apiKey, baseUrl) {
  const base = safeProviderBase(baseUrl, baseUrl);
  if (!base) return json({ error: { type: "configuration_error", message: `Invalid HTTPS ${protocol} provider base URL.` } }, 503);

  const incoming = new URL(request.url);
  const path = incoming.pathname;
  const allowed = ROUTES[protocol];
  if (!allowed?.has(path)) return json({ error: { type: "not_found", message: "Unsupported provider route." } }, 404);

  const target = new URL(base + path);
  target.search = incoming.search;
  if (protocol === "gemini") target.searchParams.set("key", apiKey);

  let body;
  if (request.method !== "GET" && request.method !== "HEAD") {
    const length = Number(request.headers.get("content-length") || 0);
    if (length > 4 * 1024 * 1024) {
      return json({ error: { type: "invalid_request_error", message: "Request body exceeds the 4 MiB FastEdge limit." } }, 413);
    }
    body = await request.arrayBuffer();
    if (body.byteLength > 4 * 1024 * 1024) {
      return json({ error: { type: "invalid_request_error", message: "Request body exceeds the 4 MiB FastEdge limit." } }, 413);
    }
  }

  const controller = new AbortController();
  const timeout = setTimeout(() => controller.abort("FastEdge upstream deadline exceeded"), 850);
  try {
    const upstream = await fetch(target.toString(), {
      method: request.method,
      headers: upstreamHeaders(request, protocol, apiKey),
      body,
      redirect: "manual",
      signal: controller.signal,
    });

    // Do not buffer the upstream body: return its stream directly so SSE can
    // begin flowing immediately. PAYG's one-second wall-clock limit still
    // means long generations may be terminated by the platform.
    const responseHeaders = new Headers();
    for (const [key, value] of upstream.headers) {
      const lower = key.toLowerCase();
      if (["connection", "transfer-encoding", "content-length", "content-encoding"].includes(lower)) continue;
      responseHeaders.set(key, value);
    }
    responseHeaders.set("cache-control", "no-store");
    responseHeaders.set("access-control-allow-origin", "*");
    return new Response(upstream.body, {
      status: upstream.status,
      statusText: upstream.statusText,
      headers: responseHeaders,
    });
  } catch (error) {
    const timedOut = controller.signal.aborted;
    return json({
      error: {
        type: timedOut ? "upstream_timeout" : "upstream_connection_error",
        message: timedOut
          ? "The upstream did not return response headers within the FastEdge request budget."
          : "Could not connect to the configured AI provider.",
      },
    }, timedOut ? 504 : 502);
  } finally {
    clearTimeout(timeout);
  }
}

export async function handle(request) {
  const url = new URL(request.url);
  const method = request.method.toUpperCase();

  if (method === "OPTIONS") return corsPreflight();

  if (method === "GET" && (url.pathname === "/" || url.pathname === "/health")) {
    return json({
      name: "DynamicGateway",
      runtime: "gcore-fastedge",
      status: "ok",
      mode: "provider-proxy",
      providers: {
        openai: Boolean(env("OPENAI_API_KEY")),
        anthropic: Boolean(env("ANTHROPIC_API_KEY")),
        gemini: Boolean(env("GEMINI_API_KEY")),
      },
      limits: { requestBodyBytes: 4 * 1024 * 1024, upstreamHeadersMs: 850 },
    });
  }

  if (!isAuthorized(request)) {
    return json({
      error: {
        type: env("GATEWAY_CLIENT_API_KEY") ? "authentication_error" : "configuration_error",
        message: env("GATEWAY_CLIENT_API_KEY")
          ? "A valid gateway API key is required."
          : "Set GATEWAY_CLIENT_API_KEY in the Gcore FastEdge application secrets.",
      },
    }, env("GATEWAY_CLIENT_API_KEY") ? 401 : 503);
  }

  if (method === "GET" && url.pathname === "/v1/models") {
    const models = (env("GATEWAY_MODELS") || "").split(",").map(x => x.trim()).filter(Boolean);
    return json({ object: "list", data: models.map(id => ({ id, object: "model", owned_by: "configured-provider" })) });
  }

  if (method === "POST" && ROUTES.openai.has(url.pathname)) {
    const key = env("OPENAI_API_KEY");
    if (!key) return json({ error: { type: "configuration_error", message: "Set OPENAI_API_KEY in Gcore FastEdge application secrets." } }, 503);
    return proxy(request, url, "openai", key, env("OPENAI_BASE_URL") || "https://api.openai.com");
  }

  if (method === "POST" && ROUTES.anthropic.has(url.pathname)) {
    const key = env("ANTHROPIC_API_KEY");
    if (!key) return json({ error: { type: "configuration_error", message: "Set ANTHROPIC_API_KEY in Gcore FastEdge application secrets." } }, 503);
    return proxy(request, url, "anthropic", key, env("ANTHROPIC_BASE_URL") || "https://api.anthropic.com");
  }

  const geminiMatch = url.pathname.match(/^\/v1beta\/models\/([A-Za-z0-9._-]+):(generateContent|streamGenerateContent)$/u);
  if (method === "POST" && geminiMatch) {
    const key = env("GEMINI_API_KEY");
    if (!key) return json({ error: { type: "configuration_error", message: "Set GEMINI_API_KEY in Gcore FastEdge application secrets." } }, 503);
    const upstreamBase = safeProviderBase(env("GEMINI_BASE_URL"), "https://generativelanguage.googleapis.com");
    if (!upstreamBase) return json({ error: { type: "configuration_error", message: "Invalid HTTPS Gemini base URL." } }, 503);
    const rewritten = new URL(request.url);
    rewritten.pathname = `/v1beta/models/${geminiMatch[1]}:${geminiMatch[2]}`;
    return proxy(new Request(rewritten, request), rewritten, "gemini", key, upstreamBase);
  }

  return json({ error: { type: "not_found", message: "Route not found." } }, 404);
}

if (typeof addEventListener === "function") {
  addEventListener("fetch", (event) => {
    event.respondWith(handle(event.request).catch(() =>
      json({ error: { type: "internal_error", message: "Request failed." } }, 500)
    ));
  });
}
