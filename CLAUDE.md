# CLAUDE.md

## What this is

A 24-hour POC of a Standard Webhooks-compliant ingestion service for DVault
Partnership Engineering — it exists to prove to a security-focused PAM reviewer
that partner security events can be authenticated, replay-proofed, throttled,
audited, and acted on, so security depth is the graded material and everything
must read as a real product effort.

## Commands

These are the only sanctioned entry points (scaffolded in slice 1; see
docs/design.md §4):

- Build: `dotnet build`
- Unit + integration tests: `dotnet test --filter "Category!=E2E"`
- E2E (boots the full Compose stack; **required before every merge** — ADR-0009):
  `dotnet test --filter Category=E2E`
- Run the demo stack: `docker compose up --build --wait`
  (tear down: `docker compose down -v`)

## Docs

- `docs/spec.md` — authoritative scope (§4.1–4.7). When in doubt, the spec wins.
- `docs/design.md` — architecture, tech stack rationale, and the nine-slice plan;
  each slice is self-contained (boundary, definition of done, spec tag).
- `docs/decisions.md` — ADR-0001..0015.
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
  `TimeProvider`. Integration tier: fixture-managed Redis container only. Real
  OpenBao is exercised only in E2E.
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
