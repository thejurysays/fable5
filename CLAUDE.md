# CLAUDE.md

## What this is

A 24-hour POC of a Standard Webhooks-compliant ingestion service for DVault
Partnership Engineering — it exists to prove to a security-focused PAM reviewer
that partner security events can be authenticated, replay-proofed, throttled,
audited, and acted on, so security depth is the graded material and everything
must read as a real product effort.

## Commands

The only sanctioned entry points:

- Build: `dotnet build` (solution root; `DVault.Webhooks.sln`)
- Unit + integration tests: `dotnet test --filter "Category!=E2E"`
  (integration tier starts its own Redis and OpenBao via Testcontainers —
  Docker must be up)
- E2E (boots the full Compose stack; **required before every merge** — ADR-0009):
  `dotnet test --filter Category=E2E`
  (generates a random gitignored `.env` when none exists; tears the stack down)
- Run the demo stack: `docker compose up --build --wait` — needs a `.env`
  (copy `.env.example`); receiver is the stack's only host-published port,
  `http://localhost:18080` (tear down: `docker compose down -v`)

## Layout

- `src/DVault.Webhooks.Shared` — every boundary interface and contract
  (`Keys`, `Signing`, `Audit`, `Queueing`, `Throttling`, `Store`, `Handlers`).
  Later slices replace the remaining slice-1 stubs (`NoOpEventQueue`, …) behind
  these interfaces without changing call sites; slice 2 filled in `Signing`
  (BouncyCastle Ed25519) and the OpenBao `IPartnerKeyProvider`.
- `src/DVault.Webhooks.Receiver` — minimal API; DI registrations live in
  `Program.cs`, which must keep its trailing `public partial class Program`
  (the unit tier's `WebApplicationFactory` needs it).
- `src/DVault.Webhooks.Sender` — mock-partner host (scenario engine lands slice 8).
- `src/DVault.Webhooks.Seed` — one-shot registration ceremony (`SeedRunner`):
  partner keys + scoped policies/tokens into OpenBao, token/fixture files onto
  the compose `seed-output` volume. Only consumer of the dev root token.
- `tests/DVault.Webhooks.Tests.{Unit,Integration,E2E}` — E2E tests carry
  `[Trait("Category", "E2E")]`; the other tiers carry no Category trait.
  Integration tests share `RedisContainerFixture` (authenticated Redis) and
  `OpenBaoContainerFixture` (dev-mode OpenBao — ADR-0016).
- `appsettings.example.json` mirrors `appsettings.json` — change both together;
  secrets go in neither (env vars / gitignored `.env` only).

## Docs

- `docs/spec.md` — authoritative scope (§4.1–4.7). When in doubt, the spec wins.
- `docs/design.md` — architecture, tech stack rationale, and the nine-slice plan;
  each slice is self-contained (boundary, definition of done, spec tag).
- `docs/decisions.md` — ADR-0001..0016.
- `docs/lessons.md` — **consult at session start**; record new project lessons
  there (corrections and confirmed approaches alike, with the why).
- `docs/fable5-lessons.md` — **consult at session start**; agent-workflow and
  tooling lessons (subagent reviews, environment quirks) go here, not in
  lessons.md.

## Do Not

- No keys or tokens in the repo, images, compose files, or logs — the OpenBao
  dev root token lives only in a gitignored `.env`.
- Never log or audit raw payloads — entries carry ids/reasons only, with
  attacker-controlled strings length-capped and escaped.
- Never call external services in unit or integration tests. Unit tier: no
  external dependencies, in-memory `IPartnerKeyProvider`, injected
  `TimeProvider`. Integration tier: fixture-managed local containers only
  (Redis, OpenBao — ADR-0016).
- Never merge a slice without all three test tiers green, run by you via the
  commands above (ADR-0009).
- Never weaken fail-closed behavior: Redis down, or OpenBao down with a cold
  cache → 503; verification, dedupe, and throttling are never skipped.
- Never parse the request body to discover partner identity — it comes from the
  URL route segment only (ADR-0014).
- Never target anything but `net8.0`; never pin a non-multi-arch image (host is
  linux/arm64, CI is amd64).

## Process

- Work merges to main in vertical slices per docs/design.md §4. Every merge:
  `CHANGELOG.md` entry + SemVer bump (0.x), `docs/decisions.md` current
  (spec acceptance criterion 7).
