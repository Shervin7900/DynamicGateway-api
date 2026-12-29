import { getEnv } from "fastedge::env";
import { getSecret } from "fastedge::secret";
import { createStaticServer } from "@gcoredev/fastedge-sdk-js";
import { staticAssetManifest } from "./static-assets.js";
import { handle, setEnvironmentReader } from "./handler.js";

// FastEdge Secrets Manager values are read with getSecret(), not getEnv().
// Keep getEnv() as a fallback for non-sensitive configuration and local setups.
setEnvironmentReader(name => getSecret(name) ?? getEnv(name));

// This is initialized at module scope so the SDK embeds the static PWA files
// into the WASM binary at build time.
const staticServer = createStaticServer(staticAssetManifest, {});

addEventListener("fetch", (event) => {
  event.respondWith((async () => {
    const url = new URL(event.request.url);
    if (
      url.pathname === "/" ||
      url.pathname === "/index.html" ||
      url.pathname === "/manifest.webmanifest" ||
      url.pathname === "/sw.js" ||
      url.pathname === "/icon.svg"
    ) {
      return staticServer.serveRequest(event.request);
    }
    return handle(event.request);
  })().catch(() =>
    new Response(JSON.stringify({
      error: { type: "internal_error", message: "Request failed." },
    }), {
      status: 500,
      headers: {
        "content-type": "application/json; charset=utf-8",
        "cache-control": "no-store",
        "access-control-allow-origin": "*",
      },
    })
  ));
});
