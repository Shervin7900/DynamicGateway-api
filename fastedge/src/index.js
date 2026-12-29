import { getEnv } from "fastedge::env";
import { handle, setEnvironmentReader } from "./handler.js";

setEnvironmentReader(getEnv);

addEventListener("fetch", (event) => {
  event.respondWith(handle(event.request).catch(() =>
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
