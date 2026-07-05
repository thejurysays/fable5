# Architecture Decision Records

This file is a running log of significant decisions made in this project. Its purpose
is to capture **why** a decision was made — the context, constraints, and alternatives
in play at the time — not just what was decided. Future readers (including us) should
be able to revisit a decision and understand whether its original rationale still holds.

Append new entries to the end of the log using the template below. Never delete an
entry; if a decision is reversed or replaced, mark it **Superseded** or **Deprecated**
and link to the entry that replaces it.

## Status legend

| Status | Meaning |
| --- | --- |
| Proposed | Under discussion; not yet binding. |
| Accepted | Decision is in effect and should be followed. |
| Superseded | Replaced by a later decision; see the linked entry. |
| Deprecated | No longer recommended, but not replaced by a specific entry. |

## Entry template

```markdown
### ADR-NNNN: <short title>

- **ID:** ADR-NNNN
- **Date:** YYYY-MM-DD
- **Status:** Proposed | Accepted | Superseded by ADR-NNNN | Deprecated

#### Context

What situation, constraints, or problem prompted this decision?

#### Decision

What was decided, stated plainly.

#### Alternatives Considered

What other options were on the table, and why were they not chosen?

#### Consequences

What becomes easier, harder, or newly constrained as a result — including trade-offs
accepted knowingly.
```

## Log

### ADR-0001: Define the webhook payload schema in-house

- **ID:** ADR-0001
- **Date:** 2026-06-11
- **Status:** Accepted

#### Context

The project requires a partner payload schema, but none was provided. Schema structure
blocks validation, routing, and audit logging, so waiting was not an option within the
24-hour budget.

#### Decision

We define a conventional webhook envelope and treat it as the partner contract:
`{id, type, timestamp, partner_id, data}`, where `id` is the dedupe key, `type` is the
routing key, and each event type has its own required `data` fields
(`user.deprovisioned`: user_id, reason; `device.untrusted`: device_id, user_id, signal;
`policy.violation`: policy_id, user_id, severity).

#### Alternatives Considered

Waiting for a real schema from the partner — rejected because none is available and the
clock is running.

#### Consequences

Implementation is unblocked. If a real partner schema surfaces later, a mapping layer
will be needed at the boundary.

### ADR-0002: Asymmetric request signatures (ECDSA P-256) with signed timestamp

- **ID:** ADR-0002
- **Date:** 2026-06-11
- **Status:** Superseded by ADR-0011

#### Context

Security is the dominant constraint, but the project does not specify a signature
scheme. The stakeholder directed us to asymmetric (public/private key) signing rather
than a shared secret. .NET has no built-in Ed25519 support.

#### Decision

The partner signs `{unix_timestamp}.{raw_body}` with its private key; the receiver
verifies with the partner's public key (loaded from config, keyed by `partner_id`)
using ECDSA over NIST P-256 via the built-in `ECDsa` class. Signature travels in
`X-Webhook-Signature: t=<unix_ts>,v1=<base64>`. Requests older than ±5 minutes are
rejected (replay window), and event ids are deduped in memory.

#### Alternatives Considered

- HMAC-SHA256 with a shared secret (Stripe-style) — simpler, but a leaked receiver
  config would let an attacker forge events; rejected by stakeholder direction.
- Ed25519 — the preferred modern algorithm, but requires a third-party dependency
  (NSec/BouncyCastle) in .NET; built-in ECDSA keeps the crypto supply-chain surface at
  zero.

#### Consequences

The receiver holds no forgery-capable secret. Key distribution reduces to placing a
public key in config. Verification is slower than HMAC, which is irrelevant at POC
scale. Key rotation is out of scope and documented as such.

### ADR-0003: HTTP contract — inline validation, async 202 ack, explicit error taxonomy

- **ID:** ADR-0003
- **Date:** 2026-06-11
- **Status:** Superseded by ADR-0012 (queue mechanism); HTTP contract carries forward

#### Context

The project requires appropriate responses and correct HTTP status codes without
defining either. Real webhook senders punish slow endpoints, which argues against
processing synchronously before acking.

#### Decision

Signature, envelope schema, and event type are validated synchronously. Valid events
are enqueued on an in-process queue (`System.Threading.Channels`) and acked immediately
with **202** plus the event id; a background worker runs the handler. Error taxonomy:
**401** missing/invalid signature, stale timestamp, or replay; **400** malformed
body/envelope; **422** authenticated but unsupported event type.

#### Alternatives Considered

- Fully synchronous 200 after handler completion — simpler and guarantees
  audit-before-ack, but less production-realistic.
- 200-and-ignore for unknown event types — avoids partner retry storms but silently
  swallows input, a bad look in a security review.

#### Consequences

Production-shaped responsiveness. Handler failures occur after the ack, so worker-side
audit entries are mandatory; retry/dead-letter handling is acknowledged as out of scope.
Queued events are lost on process crash — accepted for a POC.

### ADR-0004: Handlers apply real side effects to an in-memory store

- **ID:** ADR-0004
- **Date:** 2026-06-11
- **Status:** Accepted

#### Context

The project calls for DVault to act on events (revoking access, triggering policy), but
this is a POC with no real control plane to call.

#### Decision

An in-memory store seeded from a fixture file holds users, devices, and sessions.
Handlers genuinely mutate it (revoke sessions, drop device trust, apply policy), and a
read-only `GET /state` endpoint exposes current state so the demo shows access visibly
changing.

#### Alternatives Considered

- Stub handlers that only write audit entries — least code, but nothing observable.
- A mock downstream API recording invocations — realistic shape, but less demo-able
  than actual state changes.

#### Consequences

The demo is tangible and the store doubles as a test assertion point. State resets on
restart, which is acceptable and even convenient for repeated demos.

### ADR-0005: Audit log as append-only JSON lines, rejections included

- **ID:** ADR-0005
- **Date:** 2026-06-11
- **Status:** Accepted

#### Context

A structured audit entry per event is a hard requirement, and for a PAM audience the
audit trail is graded material. Payloads may contain PII.

#### Decision

Each entry is one JSON object — timestamp, audit id, event id, partner id, event type,
decision (accepted/rejected + reason), action taken, signature status, remote address —
appended to `audit.log` and mirrored to stdout. Rejections (bad signature, replay,
malformed, unknown type) are first-class audit entries. Raw payloads are never logged
verbatim; entries reference ids and actions.

#### Alternatives Considered

- stdout only — less code but nothing survives the process.
- Audit entries in the in-memory store behind `GET /audit` — demo-able, but an audit
  trail that vanishes on restart has exactly the wrong durability property.

#### Consequences

The trail survives the demo and is greppable. Log rotation and shipping are out of
scope.

### ADR-0006: Mock partner is a standalone sender service

- **ID:** ADR-0006
- **Date:** 2026-06-11
- **Status:** Accepted

#### Context

The project requires events to come from a mock partner, which could mean anything from
curl examples to a real process.

#### Decision

A second long-running service holds the partner private key and plays a configurable
scenario: a stream of valid events across all three types on an interval, with
deliberate bad ones (invalid signature, stale timestamp, replayed id, malformed body)
mixed in so rejection paths fire live. Its signing core is reused as the
integration-test driver.

#### Alternatives Considered

- A one-shot signing CLI — cheaper and deliberate, but less partner-like.
- Pre-signed test fixtures plus curl docs — cheapest, clumsy for live demos.

#### Consequences

The demo runs itself. Costs more build time than a CLI; mitigated by sharing the
signing core with the tests.

### ADR-0007: Stack is C#/.NET

- **ID:** ADR-0007
- **Date:** 2026-06-11
- **Status:** Accepted

#### Context

The project imposes no stack; the stakeholder chose .NET/C#.

#### Decision

ASP.NET Core minimal API for the receiver, a .NET worker/console app for the sender,
`System.Threading.Channels` for the async queue, built-in `ECDsa` for signatures (see
ADR-0002), xUnit for tests.

#### Alternatives Considered

Go (stdlib-first, smallest dependency surface), Python + FastAPI (fastest to write),
Node + TypeScript — all viable; stakeholder preference decided it.

#### Consequences

Everything needed ships in the BCL except the web framework itself. Drove the
ECDSA-over-Ed25519 call in ADR-0002.

### ADR-0008: Delivery process — vertical slices, changelog, full test pyramid

- **ID:** ADR-0008
- **Date:** 2026-06-11
- **Status:** Accepted

#### Context

24-hour budget with security as the grading focus; stakeholder wants visible,
incremental delivery.

#### Decision

Work merges to main in vertical slices, each recorded in `CHANGELOG.md` with a semantic
version bump (0.x during the POC). Deliverables: unit tests (signature verification,
replay window, schema validation, handler mutations), integration tests (every accept
and reject path against the running receiver), an automated end-to-end suite that boots
both services via Docker Compose and asserts on store state and audit entries
(runnable headless in CI), README with setup/run/demo instructions and a threat-model
section, Docker Compose for the full demo, and ADR/lessons entries kept current as
decisions are made.

#### Alternatives Considered

Single big-bang delivery at the end — rejected; slice-based merges keep the changelog
honest and de-risk the deadline.

#### Consequences

Some overhead per slice (version bump, changelog entry), traded for an auditable
delivery history — fitting, given the subject matter.

### ADR-0009: E2E suite must be runnable by the agent to validate each slice

- **ID:** ADR-0009
- **Date:** 2026-06-11
- **Status:** Accepted

#### Context

The stakeholder requires that Claude Code can run the automated E2E suite itself to
validate its work before merging a slice. Docker Engine and Compose are installed in
the WSL development environment; we assume the agent has working socket access (per
stakeholder direction).

#### Decision

The E2E suite is invoked with a single non-interactive command
(`dotnet test --filter Category=E2E`). Its fixture orchestrates
`docker compose up --build --wait`, lets the sender scenario run against the receiver,
asserts on `GET /state` and the audit log (including rejection entries), and tears the
stack down. The agent runs this suite — alongside unit and integration tests — before
every merge to main. Time-sensitive paths (replay window, stale timestamps) are made
deterministic at the integration-test level via an injected `TimeProvider`; the
composed E2E exercises real wall-clock signing. All projects target net8.0, the SDK
present in the environment.

#### Alternatives Considered

- Process-mode E2E (fixture boots Kestrel directly, no Docker) — not chosen as the
  primary mechanism, but kept as the documented fallback if Docker socket access proves
  unreliable from the agent's sandbox.
- Manual verification of slices — rejected; defeats the purpose of an automated suite.

#### Consequences

Every slice is self-verified by the same command a human or CI would run, and the E2E
suite doubles as proof the Compose demo works. The suite now depends on Docker daemon
availability; if that assumption breaks, the fallback supersedes this mechanism.

### ADR-0010: Partner keys live in OpenBao, not static config

- **ID:** ADR-0010
- **Date:** 2026-06-11
- **Status:** Accepted (testing clause amended by ADR-0016)

#### Context

The stakeholder wants a real open-source secrets manager in the project rather than
the static config file originally assumed. This refines the key-distribution clause of
ADR-0002 ("loaded from config, keyed by partner_id") and removes the "secrets manager
is out of scope" assumption. Note: HashiCorp Vault no longer qualifies — it moved to
BUSL 1.1 in 2023 and is source-available, not open source.

#### Decision

OpenBao (Linux Foundation fork of Vault, MPL-2.0, Vault-API compatible) runs as a
dev-mode container in the Compose stack. Partner public keys are stored in KV v2 at
`secret/partners/{partner_id}` (PEM). The receiver reads them via the VaultSharp
client behind an `IPartnerKeyProvider` abstraction, with a short-TTL in-memory cache
so key revocation propagates without restart. A seed script runs at stack startup,
playing the control plane: it generates the partner keypair and writes the public key
to the receiver's path and the private key to a sender-only path (in production a
partner would never share its private key; the seed merely simulates both parties of
the registration ceremony). Services authenticate to OpenBao with the dev root token
from an env var — acceptable for a POC; AppRole is the documented production path.
Unit and integration tests use an in-memory `IPartnerKeyProvider`; the E2E suite
exercises the real OpenBao path.

#### Alternatives Considered

- Static config file — zero infrastructure, but leaves "where do keys live" as a
  threat-model apology instead of a demonstrated answer.
- HashiCorp Vault — identical integration, but BUSL 1.1 fails the open-source
  requirement.
- Infisical (MIT) — needs Postgres + Redis sidecars, heavier Compose footprint and a
  younger .NET client.
- CyberArk Conjur OSS — thematically on-brand for PAM, but clunkier API and thinner
  .NET tooling for the 24h budget.

#### Consequences

The threat model strengthens: keys are centrally managed, access-controlled, and
revocable at runtime. The dependency surface grows (VaultSharp package, OpenBao
container — multi-arch, so fine on this arm64 host), and the E2E suite gains a third
service plus seed step. Key rotation remains out of scope but now has an obvious
implementation path (write new version to KV, cache TTL picks it up).

### ADR-0011: Adopt Standard Webhooks signature format — Ed25519 `v1a`

- **ID:** ADR-0011
- **Date:** 2026-06-11
- **Status:** Accepted
- **Supersedes:** ADR-0002

#### Context

The stakeholder wants the service to match standardwebhooks.com. The spec (verified
against the published document) defines exactly two schemes — `v1` HMAC-SHA256 and
`v1a` **Ed25519** — over signed content `{msg_id}.{timestamp}.{payload}`, carried in
`webhook-id` / `webhook-timestamp` / `webhook-signature` headers, with space-delimited
multiple signatures for zero-downtime key rotation. ADR-0002 chose ECDSA P-256 for BCL
purity and a Stripe-style header, which would be "almost standard" — the kind of
deviation a security reviewer notices.

#### Decision

Switch to Ed25519 (`v1a`) with the Standard Webhooks headers and signed-content
construction. Implementation via BouncyCastle: pure managed code, no native binary
loading (relevant on this arm64 host and on amd64 CI runners), permissive MIT-style
license. Verification iterates the space-delimited signature list, skipping unknown
scheme prefixes, and accepts on any match against any active key version. The ±300 s
replay window and OpenBao key residence (ADR-0010) carry forward unchanged.

#### Alternatives Considered

- Keep ECDSA P-256 — zero third-party crypto deps, but no `v1a`-compatible scheme id;
  fails the alignment requirement.
- NSec (libsodium) — faster, but ships native binaries per-RID; avoidable risk across
  arm64/amd64 environments.

#### Consequences

Any Standard Webhooks-compliant partner library can sign for us out of the box, and
the multi-signature header gives rotation semantics for free (pairs with ADR-0012's
spec requirement for dual validation). One managed package is added. ADR-0002's
threat reasoning (no forgery-capable material on the receiver) is unchanged.

### ADR-0012: Redis backbone — Streams queue, dedupe, and throttle state

- **ID:** ADR-0012
- **Date:** 2026-06-11
- **Status:** Accepted
- **Supersedes:** ADR-0003 (queue mechanism only; the HTTP contract — inline
  validation, 202 ack, error taxonomy — carries forward)

#### Context

Spec v1 requires a real message queue, at-least-once delivery, retry with
backoff + jitter, a dead-letter queue, 24-hour event-id dedupe, per-partner token
buckets and in-flight caps, and queue-depth / oldest-message-age metrics. The
in-process Channels queue from ADR-0003 provides none of the durability and cannot
share state across instances on the documented 50→5,000 RPS scale path. Redis was
mandated as the caching/state store.

#### Decision

A Redis 7 container becomes the data-plane backbone: the event queue is a Redis Stream
consumed via a consumer group (crashed-consumer messages are reclaimed and
redelivered); the DLQ is a second stream carrying failure reason and attempt history;
dedupe is `SET NX EX` on `{partner_id}:{webhook-id}` with a 24 h TTL written at
ingestion; token buckets and in-flight counters are atomic Redis operations keyed per
partner. Ingestion fails closed (503) when Redis is unreachable. Retry policy: base
500 ms, factor 2, full jitter, 5 attempts, then DLQ.

#### Alternatives Considered

- Keep `System.Threading.Channels` — simplest, but queued events die with the process
  and nothing is shareable across instances.
- Kafka or RabbitMQ — real brokers, but heavier than a POC needs when Redis is already
  mandated and provides streams, TTLs, and atomic counters in one container.

#### Consequences

Crash-safe at-least-once delivery, which makes idempotent handlers mandatory (spec
§4.5 defines them so). Queue depth (`XLEN`) and oldest-age metrics come almost free.
One more container in Compose and the E2E stack. Multi-instance scaling becomes "run
more replicas," not a redesign.

### ADR-0013: Spec v1 scope — build the production-shaped middle, document the edges

- **ID:** ADR-0013
- **Date:** 2026-06-11
- **Status:** Accepted

#### Context

The stakeholder's draft requirement set was reviewed against time, security,
complexity, and Standard Webhooks alignment: implementing everything would cost
roughly 35–45 hours against a 24-hour budget. Three items carried most of the
overrun while adding the least core value: deploying Retraced (~5–8 h), an Nginx mTLS
edge (~4–5 h), and a live alerting stack (~2–4 h).

#### Decision

Adopt into spec v1: Standard Webhooks alignment (ADR-0011), versioned keys with a
dual-validation rotation window, the Redis backbone (ADR-0012), retries + DLQ, the six
required metrics via a `/metrics` endpoint, correlation-id propagation, URL versioning
(`/v1/`), `/healthz`, GitHub Actions CI, and a < 50 ms p95 ack target. Defer to
non-goals, each with a documented production path: the mTLS edge, Retraced deployment
(the `IAuditSink` abstraction from ADR-0005 keeps the file sink and leaves Retraced a
drop-in second sink), and live Prometheus/Alertmanager (alert rule files ship in the
repo and must reference real metric names — spec acceptance criterion 8). The full
spec is `docs/spec.md` §4.1–4.7.

#### Alternatives Considered

- Build the full draft set — blows the budget roughly 2×, and the overrun buys edge
  infrastructure rather than core webhook correctness.
- Cut observability instead — cheaper, but guts exactly the story a PAM reviewer
  grades hardest.

#### Consequences

The 24-hour budget is plausible again with security depth intact (signing, replay,
dedupe, throttling, fail-closed behavior, revocable keys). The threat model must
honestly present the deferrals. Alert rules are verifiable only by lint against
metric names, not by firing.

### ADR-0014: Pre-implementation security review — partner id in the URL, throttle integrity, atomic dedupe, scoped tokens

- **ID:** ADR-0014
- **Date:** 2026-06-11
- **Status:** Accepted

#### Context

Before implementation began, a fresh-context security review of `docs/design.md`,
`docs/spec.md`, and the ADRs examined secret handling, webhook authenticity, and
replay protection. Its central finding: the §4.5 pipeline was unimplementable as
written. Throttling and key lookup require a claimed `partner_id` *before* signature
verification, but the only specified carrier was the JSON body — which §4.4 forbids
parsing pre-authentication. The likely improvisation (a pre-auth partial JSON parse)
would have silently violated the spec's own rule. The review also found the
pre-auth throttle bypassable (a fresh fake `partner_id` per request earns a fresh
token bucket, unbounded attacker-controlled Redis keys, and per-request OpenBao
lookups) and weaponizable (unsigned junk under a known partner id starves that
partner's bucket); that the shared dev root token let the receiver read the
sender-only private-key path, voiding the "no forgery-capable material on the
receiver" claim; a partial-failure window between the dedupe `SET NX` and the
`XADD` in which an event is marked seen but never enqueued (silent loss); missing
charset/length grammars on ids that flow into OpenBao paths and Redis keys; an
unbounded `webhook-signature` list enabling ~100–400× signature-CPU amplification;
in-flight counters that leak on crash; unspecified Redis/OpenBao network exposure
(pipeline-bypass queue poisoning); the unauthenticated read surface missing from the
§4.2 non-goals; and unhandled KV v2 soft-delete semantics for key revocation.

#### Decision

Adopt the following into the spec and design (spec revised in place, same date):

1. **Partner identity moves to the URL:** `POST /v1/webhooks/{partner_id}`. The
   route segment is the claimed identity for throttling and key lookup; the body is
   never parsed to discover identity. Post-verification, envelope `partner_id` must
   equal the route partner id (400 on mismatch, both ids audited).
2. **Identifier grammars, enforced before any key construction:** `partner_id`
   matches `^[A-Za-z0-9_-]{1,64}$`, `webhook-id` matches `^[A-Za-z0-9_-]{1,128}$`
   (subsumes the Standard Webhooks no-`.` rule and excludes `:`/`../` shapes).
3. **Throttle integrity:** a cached registered-partner check (refreshed on the
   ≤60 s key-cache cycle, unknown lookups negative-cached 60 s) runs before any
   throttle state is created — unregistered ids get 401 with zero Redis/OpenBao
   writes; a coarse global pre-throttle (capacity 200, refill 100/s, configurable)
   sits ahead of the per-partner buckets; in-flight slots are per-request keys with
   a 30 s TTL so crashes cannot leak them.
4. **Signature-list cap:** at most 4 `v1a` entries per request (rotation overlap
   needs at most 2); more rejects 401.
5. **Atomic dedupe + enqueue:** the dedupe claim and stream append execute in one
   Redis Lua script — a single round trip the receiver cannot crash between.
6. **Scoped OpenBao tokens:** the seed creates per-service policies and tokens
   (receiver read-only on partner public keys; sender confined to its private-key
   path); the dev root token is consumed by the seed alone, supplied via a
   gitignored `.env`, and never injected into service containers.
7. **Stack exposure:** Redis and OpenBao are not published to the host; Redis
   requires authentication; the worker treats schema-invalid stream messages as
   non-retryable → DLQ (defense in depth against direct stream writes).
8. **Read surface and seeding:** the unauthenticated read/operational endpoints
   become an explicit §4.2 non-goal with an edge-auth production path; access-store
   fixtures arrive as a file the receiver reads at startup — no admin endpoint.
9. **Revocation vs KV v2 soft delete:** the key provider treats versions carrying a
   `deletion_time` or destroyed flag as inactive.
10. **Audit hygiene:** attacker-controlled strings are length-capped and escaped
    before being written to audit entries.

Residual risk, accepted and documented in the threat model: unsigned junk under a
*known* partner id can still exhaust that partner's bucket. The production close-out
is the mTLS edge (ADR-0013), where client-certificate identity replaces the claimed
id.

#### Alternatives Considered

- An `x-partner-id` header instead of a route segment — equally sound; the route was
  chosen because per-partner endpoint URLs are established webhook practice, survive
  header-normalizing proxies, and give the future mTLS edge a natural place to match
  path identity against client-certificate identity.
- 401 for the envelope/route partner mismatch (the reviewer's suggestion) — 400 was
  chosen to mirror the existing `webhook-id` ≠ body `id` rule: both are post-auth
  envelope-consistency failures, and error bodies are generic either way.
- Closing the dedupe window by ordering `XADD` before `SET NX` — rejected: it
  re-enqueues every duplicate, breaking the not-re-enqueued rule; the Lua script
  removes the window without changing semantics.
- Treating the throttle findings as threat-model documentation only — rejected: the
  registered-partner pre-check and global pre-throttle are cheap and protect the POC
  itself, not just a hypothetical production deployment.

#### Consequences

The pipeline is implementable without violating §4.4, and slice 3/4 boundaries gain
concrete tests (traversal-shaped ids, signature-list cap, dedupe atomicity, crashed
in-flight reclaim). The endpoint shape changes before any code exists, so only the
sender contract and tests are affected. The seed grows policy/token issuance, which
makes the AppRole production path a like-for-like swap. One Lua script enters the
ingestion hot path. The "no forgery-capable material on the receiver" claim from
ADR-0002/0011 becomes true in the POC, not just in production.

### ADR-0015: Verification-audit fixes — seventh metric, log payload hygiene, Redis persistence disclosure

- **ID:** ADR-0015
- **Date:** 2026-06-11
- **Status:** Accepted

#### Context

A fresh-context audit of `docs/design.md` against the spec's verification criteria
found two coverage gaps and one documentation weakness. First, §4.6 requires the
replay distinction (in-window `duplicate` vs out-of-window
`timestamp_out_of_tolerance`) to be "observable in metrics", but none of the six
required metrics could express it — duplicates are 2xx (invisible in success rate)
and timestamp rejections are not signature failures; slice 6 had deferred
"metrics derived from audit reasons" to slice 7, which never picked them up. Second,
§4.4's "raw payloads are never logged" was enforced and tested only on the audit
path, while slice 7's structured logs carried no payload-hygiene rule or test.
Third, neither document acknowledged that the single, unpersisted Redis loses
queued-but-unprocessed events on a Redis crash — sitting awkwardly against the
"durable Redis Streams queue" goal wording, which addresses service crashes, not
Redis crashes.

#### Decision

1. The required metric set grows from six to seven: terminal-outcome counts labeled
   by audit reason join the original six. This absorbs slice 6's deferral, makes the
   §4.6 replay distinction (and every rejection class) observable, and updates
   acceptance criterion 2 and the alert-rule lint surface accordingly.
2. Structured logs carry ids and reasons, never raw payloads — the §4.4 rule applies
   to all log output, and slice 7's definition of done extends slice 6's leakage
   grep to the structured logs.
3. Spec §4.2's multi-instance non-goal now states plainly that Redis runs single and
   unpersisted, that a Redis crash loses queued-but-unprocessed events, and that the
   production path is AOF persistence plus a replicated or managed Redis.

#### Alternatives Considered

- Folding outcome observability into existing metrics (e.g. labels on the success
  rate) — rejected: duplicates and timestamp rejections have no home in any of the
  six metrics without overloading their semantics; a dedicated labeled counter is
  the conventional Prometheus shape.
- Enabling AOF in the POC Compose stack instead of documenting the gap — cheap to
  configure, but it expands the verification surface (persistence across E2E
  restarts) for no demo value; honest disclosure with a production path matches the
  ADR-0013 pattern for everything else at the edges.

#### Consequences

Acceptance criterion 2 and slice 7/9 assertions now reference seven metrics, and the
E2E suite must drive both replay variants to give the outcome counter non-default
values. The threat-model/durability story is now internally consistent: "durable"
claims are scoped to service crashes, with the Redis-crash case explicitly priced.

### ADR-0016: OpenBao joins the integration tier as a fixture-managed container

- **ID:** ADR-0016
- **Date:** 2026-07-05
- **Status:** Accepted (amends the testing clause of ADR-0010)

#### Context

Slice 2's definition of done (design.md §4) requires integration tests that
exercise the real OpenBao key provider: reading seeded keys, cache expiry picking
up added and removed versions, soft-deleted versions ceasing to verify, negative
caching of unknown partners, and the receiver token being unable to read the
sender path. ADR-0010 had stated that unit *and* integration tests use an
in-memory `IPartnerKeyProvider`, with the real OpenBao path exercised only in
E2E — written before the slice plan made those provider behaviors an
integration-tier deliverable. Token scoping and KV v2 soft-delete semantics
cannot be proven against an in-memory fake, and proving them through the full
Compose stack would make the E2E tier carry slow, time-manipulation-heavy tests
it is not shaped for.

#### Decision

The integration tier gains a fixture-managed OpenBao dev-mode container
(`OpenBaoContainerFixture`, Testcontainers) alongside the existing Redis fixture,
pinned to the same image as the Compose stack. The tier's rule is restated as:
fixture-managed local containers only (Redis, OpenBao) — still no external
services. The unit tier is unchanged (in-memory `IPartnerKeyProvider`, injected
`TimeProvider`); E2E still exercises OpenBao through the real Compose stack and
seed step. ADR-0010's testing sentence is amended accordingly; its key-storage
decisions are untouched.

#### Alternatives Considered

- Moving the provider behaviors to the E2E tier — keeps the old tier rule but
  deviates from the written slice DoD, slows feedback, and makes TTL/cache-expiry
  tests depend on wall-clock waits inside a full stack run.
- Testing the provider against a fake HTTP server imitating the KV v2 API —
  fast, but the tests would encode our assumptions about OpenBao (soft-delete
  metadata, policy enforcement, 404-vs-403 shapes) instead of verifying them.

#### Consequences

The integration tier now needs Docker for two container images instead of one,
and its wall-clock time grows by an OpenBao container start. In exchange,
key-rotation, revocation, negative-caching, and token-scoping behavior are
verified in seconds against the real store, and the seed logic (`SeedRunner`)
gets direct test coverage rather than only end-to-end smoke coverage.
