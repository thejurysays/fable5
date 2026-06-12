# DVault Partner Webhook Service — Design

Date: 2026-06-11. This document is the implementation-facing companion to
[`docs/spec.md`](spec.md) (v1, the authoritative scope). It records the architecture,
the technology choices with their reasons, and the slice plan for delivering the
project. Every choice here traces to a decision in
[`docs/decisions.md`](decisions.md); this document cites ADRs rather than re-arguing
them. Revised the same day to fold in the pre-implementation security review
(ADR-0014): partner identity moved to the URL path, throttle-integrity and
secret-scoping hardening, and an atomic dedupe + enqueue step.

## 1. Architecture

The system is a small set of services under one Docker Compose stack: a **receiver**
that authenticates and validates incoming webhooks before queueing them, a **worker**
(hosted service inside the receiver process) that consumes the queue and applies
domain effects to an in-memory access store, a **mock partner sender** that plays
valid and malicious traffic, **Redis** as the data-plane backbone, **OpenBao** as the
partner key store, and a one-shot **seed** step that simulates the partner
registration ceremony. TLS/mTLS termination is assumed upstream and explicitly out of
scope (spec §4.2, ADR-0013).

The worker runs in the same process as the receiver API by necessity, not
convenience: handlers mutate the in-memory access store that `GET /v1/state` reads
(spec §4.3, ADR-0004), so they must share an address space. Durability does not
depend on this — queue, dedupe, and throttle state live in Redis (ADR-0012), so the
documented scale path (more instances + a durable store) does not require
re-architecting.

```mermaid
flowchart LR
    subgraph edge["Production edge — non-goal, assumed upstream (ADR-0013)"]
        nginx["Nginx TLS / mTLS<br/>termination"]
    end

    subgraph compose["Docker Compose stack"]
        sender["Mock partner sender<br/>scenario engine · Ed25519 signing<br/>honors 429 Retry-After"]
        subgraph receiver["Receiver process (ASP.NET Core)"]
            ingest["POST /v1/webhooks/{partner_id}<br/>validation pipeline (§4.5)"]
            reads["GET /v1/state<br/>GET /metrics · GET /healthz"]
            worker["Worker (hosted service)<br/>consumer group · retry w/ jitter"]
            store["In-memory access store<br/>users · devices · sessions · violations"]
        end
        redis[("Redis 7<br/>events stream + DLQ stream<br/>dedupe keys · throttle counters")]
        bao[("OpenBao KV v2<br/>partner public keys (versioned)<br/>sender-only private key path")]
        seed["Seed (one-shot)<br/>keypair generation · store fixtures"]
        audit[/"audit.log — JSON lines,<br/>append-only via IAuditSink"/]
    end

    nginx -.-> ingest
    sender -- "signed webhooks<br/>(Standard Webhooks headers)" --> ingest
    ingest -- "XADD accepted events" --> redis
    redis -- "XREADGROUP + reclaim" --> worker
    worker -- "idempotent mutations" --> store
    worker -- "poison messages → DLQ" --> redis
    store --> reads
    ingest -- "audit every outcome" --> audit
    worker -- "audit every outcome" --> audit
    bao -- "IPartnerKeyProvider<br/>cache TTL ≤ 60 s" --> ingest
    bao -- "private key (sender path)" --> sender
    seed -- "writes key versions<br/>+ scoped service tokens" --> bao
    seed -- "fixture file<br/>(read at startup)" --> store
```

## 2. Tech stack and reasons

| Concern | Choice | Why | ADR |
| --- | --- | --- | --- |
| Language / runtime | C# on .NET 8 (`net8.0` only) | Stakeholder-chosen stack; .NET 8 is the only SDK in the environment, so all projects target `net8.0` | ADR-0007, ADR-0009 |
| Web framework | ASP.NET Core minimal API | Smallest production-grade surface for one POST endpoint plus three read endpoints; first-class middleware for size/content-type limits ahead of body reads | ADR-0007 |
| Background processing | .NET hosted services (`IHostedService`) | The spec names a hosted service for the worker; the sender is the same idiom as a long-running scenario daemon | ADR-0006, spec §4.3 |
| Cryptography | BouncyCastle Ed25519, Standard Webhooks `v1a` | Pure managed code — no per-RID native binaries, which matters on the linux/arm64 host and amd64 CI runners; .NET has no built-in Ed25519. Standard Webhooks compliance means any compliant partner library signs for us out of the box | ADR-0011 |
| Cloud services | None at runtime; GitHub Actions for CI | The POC runs entirely in local Docker Compose by design — no cloud dependency to stand up or tear down within the 24-hour budget. GitHub Actions is the single cloud service, running unit, integration, and E2E tiers on pushes and PRs (spec acceptance criterion 5). Production hosting is a documented path, not a build item | ADR-0009, ADR-0013 |
| Datastores | Redis 7 (data plane); in-memory access store (domain); append-only JSON-lines file (audit) | Redis holds everything that must survive a *service* crash or be shared across instances: queue, DLQ, 24 h dedupe keys, throttle counters — and ingestion fails closed (503) when it is unreachable. Redis itself is single and unpersisted in the POC (a documented §4.2 non-goal; production path is AOF plus a replicated/managed Redis). The domain store is in-memory deliberately (resets on restart, convenient for repeated demos). Audit goes through `IAuditSink` so Retraced can become a second sink without touching call sites | ADR-0012, ADR-0004, ADR-0005 |
| Messaging | Redis Streams + consumer group; second stream as DLQ | At-least-once delivery with crashed-consumer reclaim, queue-depth (`XLEN`) and oldest-age metrics nearly free. Kafka/RabbitMQ would be real brokers but heavier than 1–50 RPS justifies when Redis is already mandated; in-process Channels (the original choice) had no durability and no scale path. Retries: base 500 ms, factor 2, full jitter, 5 attempts, then DLQ with reason and attempt history | ADR-0012 |
| Identity provider | OpenBao (KV v2) + Ed25519 signature verification | Partner identity is cryptographic, not session-based: a request *is* the partner iff one of its versioned public keys (at most two active — rotation overlap) verifies the signature. OpenBao stores those keys — it is the Linux Foundation fork of Vault under MPL-2.0; Vault itself no longer qualifies as open source (BUSL 1.1). Access is through VaultSharp behind `IPartnerKeyProvider` with a ≤ 60 s cache, so revocation propagates without restart (KV v2 soft-deleted versions count as inactive). Services run on seed-issued scoped tokens — receiver read-only on partner public keys, sender confined to its private-key path — so the receiver holds no forgery-capable material; the dev root token is consumed by the seed alone, from a gitignored `.env`. AppRole is the documented production path. No human identity provider is in scope | ADR-0010, ADR-0011, ADR-0014 |
| Secrets handling | Seed script simulates registration | The seed generates the partner keypair, writes public key versions to `secret/partners/{partner_id}` and the private key to a sender-only path, creates the scoped OpenBao policies/tokens above, and writes the access-store fixture file the receiver reads at startup (no admin endpoint). In production a partner never shares its private key; the seed plays both parties of the ceremony | ADR-0010, ADR-0014, spec §4.3 |
| Testing | xUnit; three tiers | Unit (no external deps, in-memory key provider, injected `TimeProvider` for time-sensitive paths), integration (fixture-managed Redis container), E2E (one command, `dotnet test --filter Category=E2E`, drives the full Compose stack). The agent runs the E2E suite itself before every merge | ADR-0008, ADR-0009 |
| Containers | Docker Compose, multi-arch images | Host is WSL2 on linux/arm64, CI is amd64 — every pinned image must publish both architectures | ADR-0009, spec §4.4 |

## 3. Key runtime flows

**Partner identification.** The claimed partner id lives in the URL —
`POST /v1/webhooks/{partner_id}` — never in the body, so throttling and key lookup
need no payload parsing before authentication (ADR-0014). It must match
`^[A-Za-z0-9_-]{1,64}$` and pass a cached registered-partner check before any Redis
or OpenBao state is touched; after signature verification, the envelope `partner_id`
must equal the route partner id.

**Ingestion (request path).** The validation pipeline runs cheapest-and-unauthenticated
first, per spec §4.5: content-type → body size (256 KB, enforced before full read) →
route partner id (grammar + registered-partner check; failures create no state) →
throttle (pre-auth, to protect signature-check CPU) → required headers (`webhook-id`
grammar, ≤ 4 `v1a` signature entries) → timestamp within ±300 s (both directions) →
Ed25519 verification against every active key version, newest first → envelope
schema (including `partner_id` = route partner) → per-type `data` schema → supported
type → dedupe + enqueue as one atomic Redis script (`SET NX EX` 24 h + `XADD` in a
single round trip — no window in which an event is marked seen but never enqueued) →
`202`. Error bodies are generic; the precise reason goes only to the audit trail
(spec §4.3 rejection taxonomy).

**Throttle integrity.** Buckets key on the route partner id, but only registered
partners (cached set, ≤ 60 s refresh, unknown ids negative-cached 60 s) ever create
throttle state — rotating fake ids earns 401s, not fresh buckets. A coarse global
pre-throttle (capacity 200, refill 100/s) sits ahead of the per-partner buckets, and
in-flight slots are per-request keys with a 30 s TTL so a crashed request cannot
permanently consume capacity. Residual risk, documented in the threat model:
unsigned junk under a *known* partner id can exhaust that partner's bucket; the
production close-out is client-certificate identity at the mTLS edge.

**Fail-closed posture.** If Redis is unreachable, or OpenBao is unreachable with an
expired key cache, ingestion rejects with 503 — verification, dedupe, and throttling
are never skipped (spec §4.4). `/healthz` reflects both dependencies.

**Key rotation.** A partner holds at most two active key versions. Verification tries
newest first and accepts on any match, so old-key signatures keep verifying during
the overlap; deleting a version revokes it within the 60 s cache TTL,
demonstrable live (spec §4.5–4.6).

**Correlation.** `X-Correlation-Id` is accepted (sanitized: ≤ 64 chars, alphanumeric
plus dashes, otherwise replaced), generated when absent, echoed in every response,
and propagated through the queue message, worker, logs, and audit entries.

## 4. Slice plan

Work merges to main in vertical slices (ADR-0008). The rules:

- **Clear boundary** — each slice lists what is in and out of scope.
- **Clear definition of done** — observable behavior plus the tests that prove it;
  the slice is done when those tests pass via the standard commands.
- **No memory dependency** — each slice is fully specified by this document plus
  `docs/spec.md`. Executing a slice requires reading its entry and the cited spec
  sections, never the history of earlier sessions.
- Every slice merge carries a `CHANGELOG.md` entry with a SemVer bump (0.x), keeps
  `docs/decisions.md` current (spec acceptance criterion 7), and is validated by
  running `dotnet test` (unit + integration) and
  `dotnet test --filter Category=E2E` before merge (ADR-0009).

### Slice 1 — Scaffold (v0.1.0)

**This slice implements requirement §4.4 (constraints), §4.3 `GET /healthz`, and the
test/CI harness for acceptance criteria 1, 2, and 5 from docs/spec.md.**

- **Boundary:** solution and project layout — receiver (ASP.NET Core, hosting the
  future worker), sender (console/hosted-service), a shared library for the signing
  core and envelope contracts, and unit / integration / E2E test projects. Docker
  Compose skeleton with Redis 7, OpenBao (dev mode), and the receiver stub exposing
  `GET /healthz`; healthchecks wired so `docker compose up --wait` works. Redis and
  OpenBao ports are not published to the host, Redis requires an env-supplied
  password, and the OpenBao dev root token enters via a gitignored `.env` — never
  hardcoded in compose files (ADR-0014). GitHub Actions workflow running all three
  test tiers. CHANGELOG and SemVer process exercised for the first time. *Out:* any
  webhook logic, signing, seeding.
- **Definition of done:** `dotnet build` and `dotnet test` pass; the E2E smoke test
  (`dotnet test --filter Category=E2E`) brings the Compose stack up, gets a 200 from
  `/healthz`, and tears it down; the GitHub Actions workflow is green. The E2E
  harness exists from day one so every later slice self-validates with the same
  command.

### Slice 2 — Signing core and partner keys (v0.2.0)

**This slice implements requirement §4.3 (ingestion authentication primitives and
seeding) and §4.5 (key rules) from docs/spec.md.**

- **Boundary:** Ed25519 (`v1a`) sign and verify over
  `{webhook-id}.{webhook-timestamp}.{raw_body}` via BouncyCastle; parsing of the
  space-delimited `webhook-signature` list, skipping unknown scheme prefixes and
  rejecting more than 4 `v1a` entries (ADR-0014); timestamp tolerance ±300 s in both
  directions via injected `TimeProvider`. `IPartnerKeyProvider` with two
  implementations: in-memory (tests) and OpenBao/VaultSharp with a ≤ 60 s cache,
  reading versioned PEM keys from `secret/partners/{partner_id}`, newest version
  first, at most two active, treating KV v2 soft-deleted versions (`deletion_time`
  or destroyed flag) as inactive; it also exposes the cached registered-partner set
  (same refresh cycle) with 60 s negative caching of unknown ids. The seed service:
  generates keypair(s), writes public versions to the partner path and the private
  key to the sender-only path, creates the scoped OpenBao policies and per-service
  tokens (receiver read-only on public keys; sender confined to its path; root token
  used by the seed alone), and writes the access-store fixture file. *Out:* the HTTP
  endpoint itself.
- **Definition of done:** unit tests cover sign/verify round-trip, multi-signature
  acceptance (one valid among several), unknown-prefix skipping, the >4-entry
  rejection, both timestamp rejection directions, and newest-first multi-version
  verification; integration tests prove the OpenBao provider reads seeded keys, that
  cache expiry picks up added/removed versions, that soft-deleted versions stop
  verifying, that unknown partners are negative-cached, and that the receiver's
  token cannot read the sender path; E2E smoke still green with the seed step in the
  stack.

### Slice 3 — Ingestion endpoint (v0.3.0)

**This slice implements requirement §4.3 (ingestion), §4.5 (validation pipeline
order), and the §4.6 edge cases from docs/spec.md.**

- **Boundary:** `POST /v1/webhooks/{partner_id}` running the full §4.5 pipeline
  order with the complete rejection taxonomy (401/400/415/413/422/503 — 429 arrives
  in slice 4): route partner id validated against its grammar
  (`^[A-Za-z0-9_-]{1,64}$`) and the cached registered-partner set before any Redis
  or OpenBao key construction (ADR-0014); generic error bodies, 256 KB limit
  enforced before full body read, `webhook-id` grammar (`^[A-Za-z0-9_-]{1,128}$`,
  subsuming the no-`.` rule), `webhook-id` = body `id` and envelope `partner_id` =
  route partner checks, envelope and per-type `data` schemas with unknown fields
  ignored. Correlation-id accept/sanitize/generate/echo. Dedupe
  (`SET NX EX`, 24 h, keyed `{partner_id}:{webhook-id}`) and the `XADD` execute as
  one atomic Redis script; repeats ack `202 {status:"duplicate"}`, accepts ack
  `202 {event_id, status:"accepted"}`. Fail-closed 503 when Redis is down or OpenBao
  is down with a cold cache. *Out:* throttling, the worker, audit entries (slice 6
  wires those onto these paths).
- **Definition of done:** integration tests against the running receiver cover every
  taxonomy status and every §4.6 edge case that doesn't require the worker
  (duplicate-while-queued, future timestamp, multi-signature accept, >4 signature
  entries, oversized body without buffering, empty body, grammar-violating
  `webhook-id`, traversal-shaped route partner id touching no Redis/OpenBao state,
  envelope/route partner mismatch → 400 with both ids audited, correlation-id
  replacement, Redis-down → 503); a test proves dedupe claim and enqueue cannot
  diverge (script is the only write path); E2E suite green.

### Slice 4 — Throttling (v0.4.0)

**This slice implements requirement §4.5 (throttle rules), the §4.3 429 response,
and acceptance criterion 4 from docs/spec.md.**

- **Boundary:** per-partner token bucket (defaults: capacity 100, refill 50/s,
  configurable per partner) and a hard cap of 20 concurrently in-flight requests per
  partner, both as atomic Redis operations keyed on the *route* partner id,
  positioned pre-authentication but after the registered-partner check, so
  unregistered ids create no throttle state (ADR-0014). A coarse global pre-throttle
  (defaults: capacity 200, refill 100/s, configurable) ahead of the per-partner
  buckets. In-flight slots are per-request Redis keys with a 30 s TTL so crashed
  requests free their slots. Rejections are 429 with a `Retry-After` header. *Out:*
  sender-side backoff behavior (slice 8).
- **Definition of done:** integration tests exhaust a small configured bucket and
  assert 429 + `Retry-After` and recovery after refill; an in-flight-cap test holds
  20 slow requests and asserts the 21st is rejected; a rotating-fake-partner flood
  earns only 401s and creates zero Redis keys; a kill-mid-request test shows the
  in-flight slot freeing within the TTL (no permanent 429 ratchet); the global
  pre-throttle trips under aggregate load; E2E suite green.

### Slice 5 — Worker and domain handlers (v0.5.0)

**This slice implements requirement §4.3 (processing, `GET /v1/state`) and §4.5
(handler effects) from docs/spec.md.**

- **Boundary:** hosted-service consumer on a Redis Streams consumer group with
  pending-message reclaim for crashed consumers; routing by `type` to one handler
  per event type; the seeded in-memory access store and `GET /v1/state`. Handler
  effects per §4.5, all idempotent: `user.deprovisioned` (revoke sessions, status →
  deprovisioned), `device.untrusted` (trust → untrusted, revoke device-bound
  sessions), `policy.violation` (record keyed by event id; critical → suspend +
  revoke all sessions). Subject-not-found is a successful no-op, never retried.
  Transient failures retry with base 500 ms, factor 2, full jitter, max 5 attempts,
  then the DLQ stream with reason and attempt history; non-retryable failures go to
  the DLQ immediately, including stream messages that fail envelope validation —
  defense in depth against anything writing to Redis directly (ADR-0014). *Out:*
  audit entries (slice 6), metrics (slice 7).
- **Definition of done:** unit tests prove each handler's mutations and that
  replaying the same event id yields identical final state with no duplicate
  records; integration tests prove consumer-group redelivery after a killed
  consumer, the retry schedule, and poison-message DLQ placement with attempt
  history; `GET /v1/state` reflects mutations; E2E suite green.

### Slice 6 — Audit trail (v0.6.0)

**This slice implements requirement §4.3 (audit) and the §4.5 audit rule from
docs/spec.md.**

- **Boundary:** `IAuditSink` abstraction with the JSON-lines append-only file sink
  (Retraced is a documented future second sink — ADR-0013, not built). Exactly one
  entry per terminal outcome, wired onto the paths built in slices 3–5: accepted,
  duplicate, each rejection class (with the precise reason that the generic HTTP
  body omits), handler success, handler no-op, DLQ. Entries carry ids, partner,
  type, decision, reason, action, and correlation id — never raw payloads, with
  attacker-controlled strings length-capped and escaped before writing (ADR-0014).
  Distinct reasons distinguish in-window replay (`duplicate`) from out-of-window
  replay (`timestamp_out_of_tolerance`); the id-mismatch and partner-mismatch
  entries record both ids; correlation-id replacement is noted. *Out:* metrics
  derived from audit reasons (slice 7).
- **Definition of done:** integration tests assert exactly one entry per outcome
  across a matrix of accepts, duplicates, every rejection class, handler success,
  no-op, and DLQ; a test greps entries for raw-payload leakage and proves oversized
  or control-character-laden ids land truncated and escaped; a supplied correlation
  id appears in the worker-side entry; E2E suite green.

### Slice 7 — Observability (v0.7.0)

**This slice implements requirement §4.3 (read and operational endpoints), §4.4
(observability), and acceptance criterion 8 from docs/spec.md.**

- **Boundary:** `GET /metrics` in Prometheus text format exposing the seven required
  metrics: delivery success rate (% 2xx), end-to-end latency with p95, retry counts
  with reasons, queue depth, oldest queued message age, signature-verification
  failure count, and terminal-outcome counts labeled by audit reason — this absorbs
  slice 6's deferral and makes the §4.6 replay distinction (`duplicate` vs
  `timestamp_out_of_tolerance`) observable in metrics (ADR-0015). Structured logs
  with correlation ids across receiver, queue, and worker, carrying ids and reasons
  but never raw payloads (§4.4 — the rule applies to all logs, not just audit
  entries). `/healthz` upgraded to real Redis and OpenBao reachability checks. Alert
  rule files committed to the repo, referencing only metric names actually exposed
  (no Prometheus/Alertmanager containers — ADR-0013). *Out:* dashboards, live
  alerting.
- **Definition of done:** integration tests scrape `/metrics` after driving traffic
  and assert all seven metrics exist with non-default values, including distinct
  outcome counts for an in-window and an out-of-window replay; slice 6's
  raw-payload leakage grep is extended to the structured log output; a lint test
  cross-checks alert rule files against the exposed metric names; `/healthz`
  degrades when Redis is stopped; E2E suite green.

### Slice 8 — Mock partner sender (v0.8.0)

**This slice implements requirement §4.3 (mock partner sender service) from
docs/spec.md.**

- **Boundary:** the long-running scenario engine: valid events of all three types on
  a configurable interval, interleaved with the deliberate invalid cases — bad
  signature, stale timestamp, future timestamp, replayed id, malformed body,
  unknown type, oversized body. Honors `429 Retry-After` like a spec-compliant
  client. Reads its private key from the sender-only OpenBao path; signs with the
  shared signing core from slice 2 (also used by the test suites). Joins the
  Compose stack. *Out:* E2E assertions on scenario outcomes (slice 9).
- **Definition of done:** unit tests cover scenario-case generation and
  Retry-After backoff behavior; with the full stack up, the sender demonstrably
  produces 202s and each rejection class against the live receiver; E2E suite
  green.

### Slice 9 — Full E2E suite, README, and threat model (v0.9.0)

**This slice implements requirement §4.7 acceptance criteria 2, 3, 4, and 6 from
docs/spec.md.**

- **Boundary:** expand the E2E suite (still one non-interactive command) to assert,
  with the sender scenario running: every valid event → 202 with exact §4.5 store
  mutations and `accepted` + handler audit entries; every invalid case → its §4.3
  status and a rejection audit entry; a duplicated id mutates state exactly once
  with a `duplicate` ack; a mid-scenario key rotation where old- and new-key
  signatures both verify during the overlap; a poison event in the DLQ with attempt
  history; all seven metrics with non-default values; a supplied correlation id
  visible in the worker's audit entry; p95 ack latency < 50 ms at ≥ 10 RPS,
  reported by the run; bucket exhaustion → 429 with observable sender backoff and
  the in-flight cap exercised. README gains setup/run/demo instructions and a
  threat-model section explicitly listing each §4.2 non-goal with its production
  path (mTLS edge, Retraced, live alerting, registration control plane, durable
  store, multi-instance, rotation automation, unauthenticated read surface) plus the
  accepted residual risk from ADR-0014: known-partner bucket starvation, closed in
  production by client-certificate identity at the mTLS edge. *Out:* new runtime
  features.
- **Definition of done:** `dotnet test --filter Category=E2E` runs the complete
  scenario and all assertions above pass locally and in GitHub Actions; the README
  alone is sufficient for a newcomer to run the demo.
