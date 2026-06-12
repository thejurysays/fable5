# DVault Partner Webhook Service (POC)

A Standard Webhooks-compliant ingestion service for partner security events —
authenticated (Ed25519), replay-proofed, throttled, audited, and acted on.
Scope and architecture live in [`docs/spec.md`](docs/spec.md) and
[`docs/design.md`](docs/design.md); full setup/demo instructions and the threat
model land with slice 9.

## Prerequisites

- .NET 8 SDK
- Docker (with Compose v2) — also required by the integration test tier
  (Testcontainers)

## Run

```bash
# One-time: create the gitignored .env (any non-empty values work locally)
cp .env.example .env   # then fill REDIS_PASSWORD and BAO_DEV_ROOT_TOKEN

docker compose up --build --wait   # demo stack; receiver on http://localhost:18080
docker compose down -v             # tear down
```

## Test

```bash
dotnet test --filter "Category!=E2E"   # unit + integration (needs Docker)
dotnet test --filter Category=E2E      # full-stack E2E; creates .env if missing
```
