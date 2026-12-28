# Architecture

The gateway is a protocol-preserving reverse proxy with a small administrative control plane.

- Client authentication: Bearer token or X-Api-Key checked against Gateway:ClientApiKey.
- Admin authentication: X-Admin-Key checked against Gateway:AdminApiKey.
- Provider registry: JSON file with provider API keys encrypted by ASP.NET Core Data Protection.
- Protocol routes: OpenAI Chat Completions, OpenAI Responses, Anthropic Messages, and Gemini REST generateContent.
- Model aliases: optional per-provider map from the public model name to the upstream model name.
- Streaming: response headers and response body are streamed from the upstream using ResponseHeadersRead.

The current release deliberately does not claim cross-protocol translation. Select a provider with a matching protocol and a model alias. Production deployments should add per-client keys, quotas, persistent audit records, circuit breaking, and strict outbound host allowlists.
