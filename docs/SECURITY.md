# Security checklist

- Replace both gateway secrets with independent high-entropy values before deployment.
- Terminate TLS at a trusted reverse proxy; do not expose the admin interface to the public internet.
- Restrict inbound origin access to the reverse proxy or private network.
- Persist and back up the Data Protection key volume. Losing it makes stored provider credentials unreadable.
- Provider API keys are encrypted at rest, but anyone who can read both the key volume and provider store can decrypt them.
- Do not commit .env, provider store files, or Data Protection keys.
- Apply network egress controls. Provider BaseUrl is admin-controlled; only trusted administrators should be allowed to add providers, to reduce SSRF risk.
- Add an external rate limiter, request-size limit, and per-client usage accounting before multi-tenant production use.
- Usage telemetry is in-memory and resets on restart. It is not billing-grade accounting.
- Review upstream provider terms, model availability, data handling, and regional eligibility.
