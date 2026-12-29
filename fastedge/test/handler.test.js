import test from "node:test";
import assert from "node:assert/strict";
import { handle } from "../src/handler.js";

const originalFetch = globalThis.fetch;
const originalEnv = { ...process.env };

function setEnv(values) {
  for (const name of [
    "GATEWAY_CLIENT_API_KEY", "OPENAI_API_KEY", "OPENAI_BASE_URL",
    "ANTHROPIC_API_KEY", "ANTHROPIC_BASE_URL", "GEMINI_API_KEY",
    "GEMINI_BASE_URL", "GATEWAY_MODELS",
  ]) delete process.env[name];
  Object.assign(process.env, values);
}

test.afterEach(() => {
  globalThis.fetch = originalFetch;
  for (const name of Object.keys(process.env)) {
    if (!(name in originalEnv)) delete process.env[name];
  }
  Object.assign(process.env, originalEnv);
});

test("health endpoint is public and reports configured providers without exposing secrets", async () => {
  setEnv({ OPENAI_API_KEY: "not-returned" });
  const response = await handle(new Request("https://edge.example/health"));
  assert.equal(response.status, 200);
  const body = await response.json();
  assert.equal(body.runtime, "gcore-fastedge");
  assert.equal(body.providers.openai, true);
  assert.equal(JSON.stringify(body).includes("not-returned"), false);
});

test("API endpoints require the gateway client key", async () => {
  setEnv({ GATEWAY_CLIENT_API_KEY: "client-secret" });
  const response = await handle(new Request("https://edge.example/v1/models"));
  assert.equal(response.status, 401);
});

test("models endpoint returns the configured model list", async () => {
  setEnv({ GATEWAY_CLIENT_API_KEY: "client-secret", GATEWAY_MODELS: "gpt-4.1,claude-sonnet" });
  const response = await handle(new Request("https://edge.example/v1/models", {
    headers: { authorization: "Bearer client-secret" },
  }));
  assert.equal(response.status, 200);
  const body = await response.json();
  assert.deepEqual(body.data.map(x => x.id), ["gpt-4.1", "claude-sonnet"]);
});

test("OpenAI request forwards to the configured HTTPS provider and streams response", async () => {
  setEnv({
    GATEWAY_CLIENT_API_KEY: "client-secret",
    OPENAI_API_KEY: "provider-secret",
    OPENAI_BASE_URL: "https://api.openai.com/v1",
  });
  let captured;
  globalThis.fetch = async (url, options) => {
    captured = { url: String(url), options };
    return new Response('data: {"ok":true}\n\n', {
      status: 200,
      headers: { "content-type": "text/event-stream" },
    });
  };

  const response = await handle(new Request("https://edge.example/v1/chat/completions", {
    method: "POST",
    headers: {
      authorization: "Bearer client-secret",
      "content-type": "application/json",
    },
    body: JSON.stringify({ model: "gpt-test", messages: [{ role: "user", content: "hello" }] }),
  }));

  assert.equal(response.status, 200);
  assert.equal(response.headers.get("content-type"), "text/event-stream");
  assert.match(await response.text(), /data:/u);
  assert.equal(captured.url, "https://api.openai.com/v1/chat/completions");
  assert.equal(captured.options.headers.get("authorization"), "Bearer provider-secret");
});


test("OpenAI background response can be retrieved through the gateway", async () => {
  setEnv({
    GATEWAY_CLIENT_API_KEY: "client-secret",
    OPENAI_API_KEY: "provider-secret",
    OPENAI_BASE_URL: "https://api.openai.com/v1",
  });
  const calls = [];
  globalThis.fetch = async (url, options) => {
    calls.push({ url: String(url), options });
    if (String(url) === "https://api.openai.com/v1/responses") {
      return Response.json({ id: "resp_test_123", status: "in_progress" });
    }
    return Response.json({ id: "resp_test_123", status: "completed" });
  };

  const create = await handle(new Request("https://edge.example/v1/responses", {
    method: "POST",
    headers: {
      authorization: "Bearer client-secret",
      "content-type": "application/json",
    },
    body: JSON.stringify({ model: "gpt-4o-mini", input: "hello", background: true }),
  }));
  assert.equal(create.status, 200);
  assert.equal((await create.json()).status, "in_progress");

  const poll = await handle(new Request("https://edge.example/v1/responses/resp_test_123", {
    headers: { authorization: "Bearer client-secret" },
  }));
  assert.equal(poll.status, 200);
  assert.equal((await poll.json()).status, "completed");
  assert.equal(calls[1].url, "https://api.openai.com/v1/responses/resp_test_123");
  assert.equal(calls[1].options.method, "GET");
  assert.equal(calls[1].options.headers.get("authorization"), "Bearer provider-secret");
});

test("Anthropic adapter sets x-api-key and the required version", async () => {
  setEnv({
    GATEWAY_CLIENT_API_KEY: "client-secret",
    ANTHROPIC_API_KEY: "anthropic-secret",
  });
  let captured;
  globalThis.fetch = async (url, options) => {
    captured = { url: String(url), options };
    return Response.json({ id: "msg_test" });
  };

  const response = await handle(new Request("https://edge.example/v1/messages", {
    method: "POST",
    headers: {
      "x-api-key": "client-secret",
      "content-type": "application/json",
    },
    body: JSON.stringify({ model: "claude-test", max_tokens: 10, messages: [] }),
  }));

  assert.equal(response.status, 200);
  assert.equal(captured.url, "https://api.anthropic.com/v1/messages");
  assert.equal(captured.options.headers.get("x-api-key"), "anthropic-secret");
  assert.equal(captured.options.headers.get("anthropic-version"), "2023-06-01");
});

test("Gemini adapter sends the provider key as a query parameter", async () => {
  setEnv({ GATEWAY_CLIENT_API_KEY: "client-secret", GEMINI_API_KEY: "gemini-secret" });
  let capturedUrl;
  globalThis.fetch = async url => {
    capturedUrl = new URL(String(url));
    return Response.json({ candidates: [] });
  };

  const response = await handle(new Request("https://edge.example/v1beta/models/gemini-test:generateContent", {
    method: "POST",
    headers: {
      authorization: "Bearer client-secret",
      "content-type": "application/json",
    },
    body: JSON.stringify({ contents: [] }),
  }));

  assert.equal(response.status, 200);
  assert.equal(capturedUrl.pathname, "/v1beta/models/gemini-test:generateContent");
  assert.equal(capturedUrl.searchParams.get("key"), "gemini-secret");
});

test("unconfigured providers fail closed", async () => {
  setEnv({ GATEWAY_CLIENT_API_KEY: "client-secret" });
  const response = await handle(new Request("https://edge.example/v1/chat/completions", {
    method: "POST",
    headers: { authorization: "Bearer client-secret", "content-type": "application/json" },
    body: JSON.stringify({ model: "gpt-test", messages: [] }),
  }));
  assert.equal(response.status, 503);
});

test("provider base URLs must use HTTPS", async () => {
  setEnv({
    GATEWAY_CLIENT_API_KEY: "client-secret",
    OPENAI_API_KEY: "provider-secret",
    OPENAI_BASE_URL: "http://127.0.0.1:8080",
  });
  const response = await handle(new Request("https://edge.example/v1/chat/completions", {
    method: "POST",
    headers: { authorization: "Bearer client-secret", "content-type": "application/json" },
    body: JSON.stringify({ model: "gpt-test", messages: [] }),
  }));
  assert.equal(response.status, 503);
});

test("oversized request bodies are rejected", async () => {
  setEnv({ GATEWAY_CLIENT_API_KEY: "client-secret", OPENAI_API_KEY: "provider-secret" });
  const request = new Request("https://edge.example/v1/chat/completions", {
    method: "POST",
    headers: { authorization: "Bearer client-secret", "content-type": "application/octet-stream" },
    body: new Uint8Array(4 * 1024 * 1024 + 1),
  });
  const response = await handle(request);
  assert.equal(response.status, 413);
});

test("unknown routes return 404", async () => {
  setEnv({ GATEWAY_CLIENT_API_KEY: "client-secret" });
  const response = await handle(new Request("https://edge.example/unknown", {
    headers: { authorization: "Bearer client-secret" },
  }));
  assert.equal(response.status, 404);
});
