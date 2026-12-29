# DynamicGateway on Gcore FastEdge

This directory is the FastEdge-native runtime. It is separate from the existing ASP.NET Core implementation because FastEdge HTTP apps are WebAssembly applications built with Gcore's supported JavaScript or Rust toolchain.

## Current state

- `GET /` and `GET /health` return a runtime health document.
- `GET /v1/models` returns an empty model list until a provider adapter is configured.
- The existing chat endpoints return an explicit `503 configuration_error`. They do not pretend that AI requests are working.
- No third-party hosting or origin is used by this runtime.

## Build

Requires Node.js 22+.

```sh
cd fastedge
npm install
npm run build
```

The output is `dist/dynamicgateway.wasm`. Upload this binary as a **Modern HTTP (WASI P2)** application in Gcore FastEdge. Gcore's JavaScript SDK uses the Fetch event model and compiles the handler to WebAssembly.

## Important migration work still required

The original .NET app stores provider credentials and configuration in a local JSON file protected by ASP.NET Data Protection. That storage model cannot be copied to stateless FastEdge. Before enabling AI routes, the runtime needs:

1. A provider configuration adapter backed by Gcore FastEdge Secrets Manager / Edge Storage (never commit API keys or compile them into the WASM binary).
2. A tested outbound HTTP adapter for each provider.
3. Request-size limits, authentication, CORS policy, and per-client rate limits.
4. Explicit handling for upstream timeout and response-size limits.

The FastEdge PAYG execution allowance is 1 second per request. Full AI completions and long-lived streaming responses are not promised by this design; upstream inference commonly exceeds that execution window. Do not route production chat traffic to this app until the provider adapter and live tests pass.

## CDN

Keep the existing Gcore CDN resource. Attach a CDN Proxy-Wasm app only for edge request/response transformations that are supported by the CDN plan. The HTTP app above is a separate FastEdge app and is not automatically attached to the CDN. Configure the CDN origin and cache rules in the Gcore resource itself; do not point it at a non-Gcore hosting service.

## Official references

- [FastEdge JavaScript setup](https://gcore.mintlify.app/fastedge/getting-started/setup-javascript)
- [FastEdge overview and app types](https://gcore.mintlify.app/fastedge/getting-started)
- [FastEdge troubleshooting and runtime limits](https://gcore.mintlify.app/fastedge/troubleshooting)
