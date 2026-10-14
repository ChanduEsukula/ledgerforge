# LedgerForge JWT configuration

The API validates JWT configuration before database migrations and before listening. Outside `Development`, supply a base64-encoded key generated from at least 32 cryptographically random bytes, plus nonempty `Jwt__Issuer` and `Jwt__Audience`. Lifetimes must be valid positive integers. A minimum-length/known-default check cannot prove entropy: generate keys with a cryptographic random generator, never a human password.

For local Compose on macOS/Linux:

```sh
export JWT_SIGNING_KEY="$(openssl rand -base64 32)"
docker compose up --build -d
```

Compose requires the variable and passes it as `Jwt__SigningKey`. It uses the same non-Development validation as production. Alternatively copy `.env.example` to `.env` and insert a locally generated value; `.env` and `.env.*` are ignored by Git and excluded from Docker build contexts. Do not paste generated keys into source, logs, screenshots or shared reports. The template has no key value. Keep a local key stable across restarts when continuing existing sessions; generating another key invalidates existing access tokens.

For host execution outside Development, set `Jwt__SigningKey` (not `JWT_SIGNING_KEY`), and override issuer/audience/database configuration as appropriate. Use your deployment secret provider to inject production values; no production credentials are required for this implementation. Existing base config retains demo database defaults and is not a production deployment configuration.

Explicit Development host execution retains the legacy nonsecret sample key in `appsettings.Development.json` to preserve existing local setup. It is rejected outside Development, including base64-encoded copies. Never expose Development publicly. Production/base appsettings has no signing-key fallback. Testcontainers generates a fresh ephemeral key at runtime rather than committing a usable test key.

Both token creation and validation decode base64 to the same key bytes. Legacy raw keys are accepted only in Development. Existing deployments using raw/sample keys must rotate to a properly generated key and reauthenticate clients. This changes authentication configuration, not financial operations. The Worker does not issue tokens and does not require API JWT startup validation.

Invalid configuration errors identify the field without printing its value. Startup regression tests use an unreachable test database and assert the API rejects invalid configuration before accessing it. Integration authentication tests exercise real issued tokens with a random base64 key.
