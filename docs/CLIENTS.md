# Client compatibility notes

AiGateway preserves the upstream wire protocol. It does not translate one vendor's request schema into another.

## OpenAI-compatible applications
Use the gateway origin as the OpenAI API base URL, typically `http://localhost:8080/v1`, and use the gateway client key. Configure an enabled provider with protocol `openai`. Chat Completions and Responses are forwarded as distinct routes; the upstream provider must support the route the client selects.

## Claude Code
Claude Code uses Anthropic Messages semantics. Configure an `anthropic` provider and point Claude Code's documented Anthropic base URL setting at the gateway origin. Use the gateway client key as the Anthropic auth token according to the Claude Code version's official configuration instructions. Verify tool use, streaming, and model selection with the installed version.

## Codex
Codex custom providers require a supported Responses API configuration. Configure an OpenAI-compatible upstream that supports `/v1/responses`, then configure Codex's documented custom provider with `wire_api = "responses"` and this gateway's base URL. Do not replace built-in provider IDs unless the Codex documentation for your version explicitly supports it.

## Gemini CLI
This release exposes Gemini REST generateContent routes. Use it only if the installed Gemini CLI version officially supports configuring a custom Gemini API base URL and API key. That CLI configuration is version-dependent and is not asserted by this project.

## Antigravity
No private protocol, reverse engineering, credential interception, or undocumented endpoint is included. Do not point Antigravity at this gateway unless Google documents and supports a custom endpoint or compatible integration for your version.

## Provider eligibility
The gateway is a routing and credential-management layer, not a way to bypass provider terms, geographic eligibility, account restrictions, quotas, or safety controls. Use official APIs and accounts authorized for your use.
