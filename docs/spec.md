# DVault Partner Webhook Service — Specification v1

Date: 2026-06-11. This spec is the authoritative scope for the 24-hour POC. It was
distilled from a broader draft requirement set; items deferred for budget reasons are
listed as non-goals with production paths documented (see ADR-0013). Revised the same
day to fold in the pre-implementation security review (ADR-0014). Decision history
lives in `docs/decisions.md`.

## 4.1 Problem statement

DVault's Partnership Engineering team needs to act on security events raised by
external partners — a user deprovisioned in a partner's directory, a device flagged as
untrusted, a policy violation — by revoking access and applying policy inside DVault.
Because senders are external, every request must be authenticated, replay-proof,
rate-limited, and fully audited before anything acts on it. No ingestion path exists
today; this project builds one as a proof of concept. The service follows the
[Standard Webhooks](https://www.standardwebhooks.com) conventions so any compliant
partner library can integrate without custom client code. It targets 1–50 RPS and is
architected so scaling to higher tiers requires incremental enhancement, not redesign.

## 4.2 Goals and non-goals

### Goals

- Standard Webhooks-compliant ingestion: Ed25519 (`v1a`) signatures, `webhook-id` /
  `webhook-timestamp` / `webhook-signature` headers, replay protection, dedupe.
- Partner public keys in OpenBao, versioned, with a dual-validation window so keys
  rotate without interrupting verification.
- Predictable throttling: per-partner token bucket and in-flight cap, rejecting with
  429 + `Retry-After`.
- Asynchronous processing: durable Redis Streams queue, 202 ack, retries with
  exponential backoff + jitter, dead-letter queue, at-least-once delivery with
  idempotent handlers.
- Observability: seven core metrics on `/metrics`, structured logs with correlation
  IDs, append-only audit trail covering accepts and rejections alike.
- Demo-ability: handlers mutate a seeded in-memory access store visible at
  `GET /v1/state`; a standalone mock partner plays valid and malicious traffic.
- Verifiability: one-command, agent-runnable E2E suite; GitHub Actions CI running
  unit, integration, and E2E tiers.

### Non-goals (v1)

- **TLS termination / mTLS edge (Nginx).** Assumed upstream; the threat model
  documents the client-certificate + header-passthrough production path.
- **Deploying Retraced.** Audit flows through an `IAuditSink` abstraction; v1 ships the
  file sink only. Retraced becomes a second sink later without touching call sites.
- **Live alerting stack.** No Prometheus/Alertmanager containers; alert *rules* ship as
  files in the repo, consistent with the exposed metric names.
- **Partner portal / registration control plane.** A seed script simulates the
  registration ceremony.
- **Durable domain store.** The access store is in-memory by design and resets on
  restart.
- **Multi-instance deployment.** Single instance of each service; all shared state
  (queue, dedupe, throttle counters) already lives in Redis, so horizontal scaling is
  the documented increment. Redis itself runs as a single instance without
  persistence configured: events queued but not yet processed when Redis crashes are
  lost. The production path is AOF persistence plus a replicated or managed Redis.
- **Automated key-rotation scheduling.** Manual rotation is fully supported via key
  versions; automation is a production concern.
- **Authenticated read/operational surface.** `GET /v1/state`, `GET /metrics`,
  `GET /healthz`, and the audit file are unauthenticated demo/operations surfaces;
  the production path is edge authentication plus network policy keeping them off
  the partner-facing listener.

## 4.3 Functional requirements

### Ingestion (`POST /v1/webhooks/{partner_id}`)

- The route segment carries the *claimed* partner id — the body is never parsed to
  discover identity (ADR-0014). It must match `^[A-Za-z0-9_-]{1,64}$` and belong to
  a registered partner (checked against a cached partner set refreshed on the same
  ≤60 s cycle as keys; unknown-partner lookups are negative-cached for 60 s).
  Grammar violations and unregistered ids reject 401 before any Redis or OpenBao
  state is touched.
- Accepts a JSON envelope `{id, type, timestamp, partner_id, data}`; the envelope
  `partner_id` must equal the route partner id.
- Requires Standard Webhooks headers: `webhook-id` (matching
  `^[A-Za-z0-9_-]{1,128}$` — a grammar that also enforces the Standard Webhooks rule
  that ids never contain `.`), `webhook-timestamp` (unix seconds),
  `webhook-signature` (space-delimited list; entries are
  `v1a,<base64 Ed25519 signature>`; at most 4 `v1a` entries per request).
- Signed content is `{webhook-id}.{webhook-timestamp}.{raw_body}`. Verification tries
  every active public-key version for the claimed partner (fetched from OpenBao via a
  cached `IPartnerKeyProvider`, newest version first); any one valid signature accepts.
- Rejection taxonomy:
  - `401` — missing/unparseable signature headers, more than 4 `v1a` signature
    entries, no valid signature, unknown/unregistered or grammar-invalid partner id,
    timestamp outside tolerance (older **or newer** than 300 s).
  - `400` — malformed JSON, envelope schema violation, per-type `data` schema
    violation, header `webhook-id` ≠ body `id`, body `partner_id` ≠ route partner
    id, `webhook-id` violating its grammar (including any `.`).
  - `415` — content type other than `application/json`.
  - `413` — body larger than 256 KB (enforced before full read).
  - `422` — authenticated and well-formed, but `type` is not a supported event type.
  - `429` — token bucket exhausted or in-flight cap exceeded; includes `Retry-After`.
  - `503` — a fail-closed dependency outage (see §4.4 security).
- Error bodies are generic (no oracle revealing which check failed); the precise
  reason goes to the audit trail only.
- Dedupe: key `{partner_id}:{webhook-id}` in Redis (`SET NX EX`), 24 h TTL from first
  acceptance. Duplicates are acknowledged `202 {status:"duplicate"}`, audited, and not
  re-enqueued. The id grammars exclude `:`, so distinct (partner, id) pairs cannot
  collide on one dedupe key.
- Accepted events are appended to a Redis Stream and acknowledged
  `202 {event_id, status:"accepted"}`. The dedupe claim and the stream append execute
  as one atomic Redis script (a single round trip), so no partial-failure window
  exists in which an event is marked seen but never enqueued (ADR-0014).
- Correlation: accept `X-Correlation-Id` (sanitized: ≤64 chars, alphanumeric plus
  dashes; otherwise replaced); generate one when absent; echo it in every response and
  propagate it through queue, worker, logs, and audit entries.

### Processing (worker)

- A .NET hosted service consumes the stream via a consumer group; messages pending on
  a crashed consumer are reclaimed and redelivered.
- Routes by `type` to one handler per supported event type (domain rules in §4.5).
- Transient handler failures retry with exponential backoff and full jitter (base
  500 ms, factor 2, max 5 attempts), then move to the dead-letter stream with the
  failure reason and attempt history. Non-retryable failures go to the DLQ
  immediately.
- Stream messages that fail envelope validation — which cannot arise from the
  ingestion path — are non-retryable and move straight to the DLQ (defense in depth
  against anything writing to the stream directly).

### Read and operational endpoints

- `GET /v1/state` — current access store (users, devices, sessions, violations).
- `GET /metrics` — Prometheus text format; must expose: delivery success rate (% 2xx),
  end-to-end latency with p95, retry counts with reasons, queue depth, oldest queued
  message age, signature-verification failure count, and terminal-outcome counts
  labeled by audit reason (this is what makes the §4.6 replay distinction —
  `duplicate` vs `timestamp_out_of_tolerance` — observable in metrics; ADR-0015).
- `GET /healthz` — liveness/readiness reflecting Redis and OpenBao reachability (used
  by `docker compose --wait` and the E2E fixture).

### Audit

- Exactly one audit entry per ingestion outcome and one per processing outcome —
  rejections and duplicates included. JSON-lines, append-only, via `IAuditSink`
  (file sink in v1). Entries carry ids, partner, type, decision, reason, action,
  correlation id — never raw payloads; attacker-controlled strings are length-capped
  and escaped before writing.

### Mock partner (sender service)

- Long-running scenario engine: valid events of all three types on a configurable
  interval, interleaved with deliberate invalid cases (bad signature, stale timestamp,
  future timestamp, replayed id, malformed body, unknown type, oversized body).
- Honors `429 Retry-After` like a spec-compliant client.
- Reads its private key from a sender-only OpenBao path; its signing core is reused by
  the test suites.

### Seeding

- A startup seed step generates the partner's Ed25519 keypair(s), writes public key
  versions to `secret/partners/{partner_id}` and the private key to the sender-only
  path, and writes the access-store fixture file that the receiver reads at startup
  (no admin/seed endpoint exists on the receiver).
- The seed also creates scoped OpenBao policies and tokens: the receiver's token is
  read-only on partner public keys; the sender's token reaches only the sender path.
  The dev root token is consumed by the seed alone and never injected into the
  receiver or sender containers, so the receiver holds no forgery-capable material
  (ADR-0014).

## 4.4 Non-functional requirements

- **Performance:** p95 ingestion ack < 50 ms at 1–50 RPS with local Redis and a warm
  key cache. Key fetches never sit in the hot path (cache TTL ≤ 60 s).
- **Security:** fail closed — if Redis is unreachable, or OpenBao is unreachable with
  an expired cache, ingestion rejects with 503 rather than skipping verification,
  dedupe, or throttling. No secrets in the repo, images, or logs; the OpenBao dev
  root token lives in a gitignored `.env` (never hardcoded in compose files), is
  consumed only by the seed, and services run on seed-issued scoped tokens (AppRole
  is the documented production path). Redis and OpenBao are reachable only on the
  Compose network — no host-published ports — and Redis requires authentication. Raw
  payloads are never logged. Signature checks run before any payload parsing beyond
  size/type limits — partner identity comes from the URL, never from the body.
- **Reliability:** at-least-once from 202 ack to handler completion; handlers are
  idempotent (§4.5); consumer-group reclaim covers worker crashes; the DLQ guarantees
  no silent loss.
- **Scale path (documented, not built):** services are stateless; queue, dedupe, and
  throttle state live in Redis — so 50→5,000 RPS is "run more instances, size Redis,"
  not a redesign.
- **Constraints:** .NET 8 (`net8.0`) only; Redis 7.x; OpenBao; Docker Compose on WSL2;
  host is linux/arm64 so all images must be multi-arch; Ed25519 via BouncyCastle
  (managed, no native binaries). CI is GitHub Actions running unit, integration, and
  E2E on pushes and PRs.

## 4.5 Domain rules

**Validation pipeline order (cheap and unauthenticated first; rejecting early is always
safe):** content-type → body size → partner id from the route (grammar + cached
registered-partner check; failures create no state) → throttle → required headers
present (id grammar, signature-list cap) → timestamp tolerance → signature
verification → envelope schema (including `partner_id` = route partner) → per-type
`data` schema → supported type → dedupe + enqueue (one atomic script).

**Envelope rules:**

- Body `id` must equal the `webhook-id` header; `partner_id` must equal the route
  partner id — which is necessarily the partner whose key verified the signature.
  The envelope `timestamp` (RFC 3339) is informational;
  the *authenticated* time source is the signed `webhook-timestamp` header.
- Per-type `data` contracts (unknown extra fields are ignored for forward
  compatibility):
  - `user.deprovisioned` — requires `user_id`, `reason`.
  - `device.untrusted` — requires `device_id`, `user_id`, `signal`.
  - `policy.violation` — requires `policy_id`, `user_id`,
    `severity ∈ {low, medium, high, critical}`.

**Handler effects (all idempotent — replaying the same event id yields the same final
state and no duplicate records):**

- `user.deprovisioned`: revoke all active sessions for `user_id`; set user status to
  `deprovisioned`.
- `device.untrusted`: set the device's trust to `untrusted`; revoke sessions bound to
  that device.
- `policy.violation`: record the violation against the user, keyed by event id (so a
  redelivery cannot double-record); if `severity = critical`, additionally suspend the
  user and revoke all their sessions.
- Subject not found in the store: audit `no_op: subject_not_found` and treat as
  success — never retried.

**Key rules:** a partner has at most two active public-key versions (rotation overlap);
verification tries newest first; removing a version revokes it within the cache TTL.
KV v2 deletion is soft — the key provider treats versions carrying a `deletion_time`
or destroyed flag as inactive, so revocation works without requiring destroy.

**Throttle rules:** token bucket per `partner_id` (defaults: capacity 100, refill
50/s, configurable per partner) plus a hard cap of 20 concurrently in-flight requests
per partner; both reject with 429 + `Retry-After`. Throttling keys on the *claimed*
partner id from the route (it runs pre-authentication, to protect signature-check
CPU) — but only after the registered-partner check, so unregistered ids create no
throttle state, no Redis keys, and no OpenBao traffic (ADR-0014). A coarse global
pre-throttle (defaults: capacity 200, refill 100/s, configurable) sits ahead of the
per-partner buckets. In-flight slots are per-request Redis keys with a 30 s TTL, so
a crash mid-request cannot leak slots permanently. Residual risk, accepted and
documented in the threat model: unsigned junk under a *known* partner id can exhaust
that partner's bucket; the production close-out is the mTLS edge, where
client-certificate identity replaces the claimed id.

**Audit rule:** every terminal outcome — accepted, duplicate, each rejection class,
handler success, handler no-op, DLQ — produces exactly one audit entry.

## 4.6 Edge cases

- `webhook-signature` contains several entries and only one verifies → accept (this is
  how rotation works). Entries with unknown scheme prefixes (e.g. `v1,`) are skipped,
  not errors.
- Timestamp more than 300 s in the *future* → 401 (clock-skew/replay guard works both
  directions).
- Valid signature but `webhook-id` ≠ body `id` → 400; the audit entry records both.
- Duplicate arrives while the original is still queued, unprocessed → still deduped
  (the dedupe key is written at ingestion, not at processing).
- Replayed request *inside* the tolerance window with a known id → 202 duplicate
  (audited as `duplicate`); replay *outside* the window → 401 (audited as
  `timestamp_out_of_tolerance`). Distinct audit reasons, both observable in metrics.
- Worker crashes mid-handler → message redelivered via consumer-group reclaim;
  idempotent mutations make the redelivery harmless.
- Deterministically failing (poison) message → exhausts 5 attempts → DLQ with reason
  and attempt history; never blocks the stream.
- Redis down → ingestion returns 503 (fail closed); `/healthz` degrades; nothing is
  silently accepted unverified for dedupe/throttle.
- OpenBao down, key cache warm → service keeps verifying until TTL expiry; cache
  expired → 503 fail closed.
- Partner key deleted in OpenBao (revocation) → requests fail 401 within ≤ 60 s (cache
  TTL), demonstrable live.
- Old-key signatures during a rotation overlap → accepted; after the old version is
  removed → 401.
- Empty body → 400. `Content-Length` over limit → 413 without buffering the body.
- `webhook-id` violating its grammar — including any `.` — → 400 (a `.` would
  corrupt the dot-delimited signed content; Standard Webhooks requires ids never
  contain it).
- Route partner id with a path-traversal shape (`../`) or any other grammar
  violation → 401, before any Redis or OpenBao key is constructed.
- Valid signature under the route partner's key but envelope `partner_id` naming a
  different partner → 400; the audit entry records both ids.
- More than 4 `v1a` signature entries → 401 (caps verification work; legitimate
  rotation overlap never needs more than 2).
- Receiver killed between dedupe claim and enqueue — impossible by construction:
  both run in one atomic Redis script.
- Receiver killed while requests are in flight → those in-flight slots free within
  the 30 s TTL; the partner is not ratcheted toward a permanent 429.
- Supplied `X-Correlation-Id` over 64 chars or with invalid characters → replaced with
  a generated one (noted in the audit entry).
- Payload bodies may legitimately contain `.` and unicode — only headers are
  constrained.

## 4.7 Acceptance criteria

1. `dotnet test` passes: unit tier (no external dependencies) and integration tier
   (fixture-managed Redis container; in-memory key provider).
2. `dotnet test --filter Category=E2E` — one non-interactive command — brings up the
   full Compose stack (Redis, OpenBao, seed, receiver, sender), runs the scenario, and
   asserts:
   - every valid scenario event → 202, the store mutates exactly per §4.5, and an
     `accepted` + handler audit entry exists;
   - every invalid scenario case → its §4.3 status code and a rejection audit entry;
   - a duplicated event id mutates state exactly once and yields a `duplicate` ack;
   - a key rotation mid-scenario: events signed with old and new keys both verify
     during the overlap;
   - a poison event lands in the DLQ with attempt history;
   - `/metrics` exposes all seven required metrics with non-default values;
   - a correlation id supplied at ingestion appears in the worker's audit entry.
3. The E2E run reports p95 ack latency < 50 ms at ≥ 10 RPS.
4. Exhausting a partner's token bucket yields 429 with `Retry-After`, and the mock
   partner demonstrably backs off; the 20-request in-flight cap is exercised.
5. The GitHub Actions workflow runs all three tiers and is green on the main branch.
6. The README contains setup/run/demo instructions and a threat-model section that
   explicitly lists the §4.2 non-goals with their production paths.
7. Every slice merged to main carries a `CHANGELOG.md` entry with a SemVer bump, and
   `docs/decisions.md` reflects all decisions current at merge time.
8. Alert rule files exist in the repo and reference only metric names actually exposed
   on `/metrics`.
