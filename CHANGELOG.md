# Changelog

All notable changes to this project are documented here. Each entry corresponds to a
slice of work merged to main. Format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/);
versioning follows [Semantic Versioning](https://semver.org/) (0.x during the POC).

## [Unreleased]

### Added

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
