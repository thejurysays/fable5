# Lessons

Lessons learned across sessions. One lesson per entry with a one-line summary at top.
Record corrections and confirmed approaches alike, including why they mattered. Update
existing notes rather than duplicating; delete notes that prove wrong.

## Testcontainers Redis with requirepass needs an authenticated wait strategy

The integration fixture runs Redis with `--requirepass` to match the compose
stack's authenticated posture (ADR-0014), but `RedisBuilder`'s default readiness
check is an unauthenticated `redis-cli ping`, which returns NOAUTH and would never
report ready. The fix is an explicit
`Wait.ForUnixContainer().UntilCommandIsCompleted("redis-cli", "-a", <password>, "ping")`
(see `tests/DVault.Webhooks.Tests.Integration/RedisContainerFixture.cs`). Also,
Testcontainers 4.x deprecates the parameterless `RedisBuilder()` — pass the pinned
image to the constructor instead of `WithImage`.

## "Open source" requirements need a license check, not a name check

When the requirement said *open-source* secrets manager, the obvious pick — HashiCorp
Vault — turned out not to qualify: it moved to BUSL 1.1 (source-available) in 2023.
OpenBao, the Linux Foundation fork under MPL-2.0, satisfies the requirement and stays
Vault-API compatible, so mature clients like VaultSharp still work. It mattered here
because a security-focused reviewer is exactly the audience that checks licenses; it
generalizes to any "must be open source" constraint — verify the current license, since
several infra staples (Vault, Terraform, Redis, Elasticsearch) have relicensed in
recent years. (See ADR-0010.)
