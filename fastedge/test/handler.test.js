import test from "node:test";
import assert from "node:assert/strict";
import { handle } from "../src/index.js";

test("health endpoint identifies the FastEdge runtime", async () => {
  const response = await handle(new Request("https://edge.example/health"));
  assert.equal(response.status, 200);
  const body = await response.json();
  assert.equal(body.runtime, "gcore-fastedge");
  assert.equal(body.status, "ok");
});

test("chat endpoint fails closed until a provider adapter is configured", async () => {
  const response = await handle(new Request("https://edge.example/v1/chat/completions", {
    method: "POST",
    headers: { "content-type": "application/json" },
    body: JSON.stringify({ model: "test", messages: [{ role: "user", content: "hi" }] }),
  }));
  assert.equal(response.status, 503);
  const body = await response.json();
  assert.equal(body.error.type, "configuration_error");
});

test("unknown routes return 404", async () => {
  const response = await handle(new Request("https://edge.example/unknown"));
  assert.equal(response.status, 404);
});
