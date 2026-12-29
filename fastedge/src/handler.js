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

let environmentReader = name => globalThis.process?.env?.[name] ?? "";

export function setEnvironmentReader(reader) {
  environmentReader = reader;
}

function env(name) {
  return environmentReader(name) ?? "";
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
  if (supplied.length !== expected.length) return false;
  let mismatch = 0;
  for (let i = 0; i < expected.length; i++) mismatch |= expected.charCodeAt(i) ^ supplied.charCodeAt(i);
  return mismatch === 0;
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


async function readLimitedBody(request, limit) {
  if (!request.body) return new ArrayBuffer(0);
  const reader = request.body.getReader();
  const chunks = [];
  let total = 0;
  while (true) {
    const { done, value } = await reader.read();
    if (done) break;
    total += value.byteLength;
    if (total > limit) {
      await reader.cancel();
      return null;
    }
    chunks.push(value);
  }
  const result = new Uint8Array(total);
  let offset = 0;
  for (const chunk of chunks) {
    result.set(chunk, offset);
    offset += chunk.byteLength;
  }
  return result.buffer;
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
  let stage = "validate_provider";
  const base = safeProviderBase(baseUrl, baseUrl);
  if (!base) return json({ error: { type: "configuration_error", message: `Invalid HTTPS ${protocol} provider base URL.` } }, 503);

  const incoming = new URL(request.url);
  const path = incoming.pathname;
  const allowed = protocol === "gemini"
    ? /^\/v1beta\/models\/[A-Za-z0-9._-]+:(generateContent|streamGenerateContent)$/u.test(path)
    : ROUTES[protocol]?.has(path) ||
      (protocol === "openai" && /^\/v1\/responses\/resp_[A-Za-z0-9_-]+$/u.test(path));
  if (!allowed) return json({ error: { type: "not_found", message: "Unsupported provider route." } }, 404);

  const basePath = new URL(base).pathname.replace(/\/$/u, "");
  const suffix = basePath.endsWith("/v1") && path.startsWith("/v1/")
    ? path.slice(3)
    : path;
  const target = new URL(base + suffix);
  target.search = incoming.search;
  if (protocol === "gemini") target.searchParams.set("key", apiKey);

  let body;
  if (request.method !== "GET" && request.method !== "HEAD") {
    stage = "read_request_body";
    console.log("DynamicGateway proxy stage:", stage);
    const length = Number(request.headers.get("content-length") || 0);
    if (length > 4 * 1024 * 1024) {
      return json({ error: { type: "invalid_request_error", message: "Request body exceeds the 4 MiB FastEdge limit." } }, 413);
    }
    try {
      body = await readLimitedBody(request, 4 * 1024 * 1024);
      console.log("DynamicGateway request body bytes:", body?.byteLength ?? 0);
    } catch (error) {
      console.error("DynamicGateway proxy failed at stage:", stage, "error:", error?.name || "Error");
      throw error;
    }
    if (body === null) {
      return json({ error: { type: "invalid_request_error", message: "Request body exceeds the 4 MiB FastEdge limit." } }, 413);
    }
  }

  try {
    stage = "upstream_fetch";
    console.log("DynamicGateway proxy stage:", stage);
    const upstream = await fetch(target.toString(), {
      method: request.method,
      headers: upstreamHeaders(request, protocol, apiKey),
      body,
      redirect: "manual",
    });

    stage = "copy_upstream_headers";
    console.log("DynamicGateway proxy stage:", stage, "status:", upstream.status);
    // Keep the upstream body streaming; do not log request or response content.
    const responseHeaders = new Headers();
    for (const [key, value] of upstream.headers) {
      const lower = key.toLowerCase();
      if (["connection", "transfer-encoding", "content-length", "content-encoding"].includes(lower)) continue;
      responseHeaders.set(key, value);
    }
    responseHeaders.set("cache-control", "no-store");
    responseHeaders.set("access-control-allow-origin", "*");
    stage = "create_gateway_response";
    console.log("DynamicGateway proxy stage:", stage);
    return new Response(upstream.body, {
      status: upstream.status,
      statusText: upstream.statusText,
      headers: responseHeaders,
    });
  } catch (error) {
    console.error("DynamicGateway proxy failed at stage:", stage, "error:", error?.name || "Error");
    return json({
      error: {
        type: "upstream_connection_error",
        message: "Could not connect to the configured AI provider.",
      },
    }, 502);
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
      limits: { requestBodyBytes: 4 * 1024 * 1024, responseMode: "stream" },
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

  if (
    (method === "POST" && ROUTES.openai.has(url.pathname)) ||
    (method === "GET" && /^\/v1\/responses\/resp_[A-Za-z0-9_-]+$/u.test(url.pathname))
  ) {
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
    return proxy(request, rewritten, "gemini", key, upstreamBase);
  }

  return json({ error: { type: "not_found", message: "Route not found." } }, 404);
}

