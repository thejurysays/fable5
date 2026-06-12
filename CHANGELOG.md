# Changelog

All notable changes to this project are documented here. Each entry corresponds to a
slice of work merged to main. Format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/);
versioning follows [Semantic Versioning](https://semver.org/) (0.x during the POC).

## [Unreleased]

## [0.1.0] - 2026-06-12

Slice 1 — scaffold (design.md §4, slice 1).

### Added

- .NET 8 solution layout: `DVault.Webhooks.Shared` (boundary interfaces and
  envelope contract), `DVault.Webhooks.Receiver` (minimal API hosting the future
  worker, `GET /healthz`), `DVault.Webhooks.Sender` (hosted-service stub for the
  slice-8 scenario engine), plus unit, integration, and E2E test projects.
- Stub boundary implementations registered in the receiver: `IPartnerKeyProvider`
  (in-memory), `ISignatureVerifier` (reject-all, fail closed), `IAuditSink`,
  `IEventQueue`, `IEventConsumer`, `IDeadLetterSink`, `IThrottleGate`,
  `IAccessStore`, injected `TimeProvider`.
- Docker Compose skeleton: password-protected Redis 7.4, OpenBao 2 (dev mode,
  root token from gitignored `.env` — see `.env.example`), receiver container
  with `/healthz` healthcheck; Redis and OpenBao publish no host ports
  (ADR-0014). All images multi-arch (arm64 host, amd64 CI — ADR-0009).
- Test harness for all three tiers: unit (`WebApplicationFactory`), integration
  (Testcontainers-managed authenticated Redis), E2E smoke
  (`dotnet test --filter Category=E2E` boots the compose stack, asserts
  `/healthz` 200, tears down).
- GitHub Actions workflow running the unit/integration and E2E tiers on pushes
  to main and PRs.
- `appsettings.json` with a `Features` section plus a committed
  `appsettings.example.json`; no secrets in either.
- Repo-wide `Directory.Build.props` (net8.0/nullable/implicit-usings invariants)
  and `tests/Directory.Build.props` (shared test-SDK/xUnit stack), keeping the
  CLAUDE.md `net8.0`-only rule in one place; `.dockerignore` so host build
  output never reaches (or cache-busts) the image build.
- CLAUDE.md gains a Layout section and command preconditions now that the
  scaffold exists.

### Changed

- Receiver host port binds loopback-only (`127.0.0.1:18080`); the Redis
  healthcheck authenticates via `REDISCLI_AUTH` instead of a process-visible
  `-a` argument.
- The E2E fixture derives the required `.env` keys from `.env.example` (tops up
  stale files) and resolves the receiver port from compose instead of
  hardcoding it.
- Removed `dotnet new` template leftovers (IIS/https launch profiles,
  `UserSecretsId`, redundant `appsettings.Development.json`, unused
  `coverlet.collector`) and the Dockerfile's unused solution-file copy layer;
  CI caches NuGet packages and scopes the E2E job to the E2E project.
- PR-review fixes: compose healthchecks poll fast only during `start_period`,
  then relax to 10 s steady state; the E2E fixture kills a timed-out
  `docker compose` process tree instead of orphaning it; the
  idle-until-cancelled stub idiom lives once in `Shared/CancellationTasks.cs`.

Pre-implementation groundwork merged ahead of this first version:

- `docs/design.md` — architecture diagram, tech stack rationale, and the nine-slice
  delivery plan derived from `docs/spec.md` v1.
- ADR-0014 plus matching `docs/spec.md` / `docs/design.md` revisions from the
  pre-implementation security review: partner id moves to the URL path
  (`POST /v1/webhooks/{partner_id}`), registered-partner pre-check and global
  pre-throttle, identifier grammars, signature-list cap, atomic dedupe + enqueue,
  scoped OpenBao tokens, stack network hardening, and audit-string hygiene.
- ADR-0015 verification-audit fixes: a seventh required metric (terminal-outcome
  counts by audit reason, making the replay distinction observable), the
  no-raw-payload rule extended to structured logs with a matching test, and explicit
  disclosure of the unpersisted single-Redis durability boundary in §4.2.
