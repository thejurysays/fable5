# Lessons

Lessons learned across sessions. One lesson per entry with a one-line summary at top.
Record corrections and confirmed approaches alike, including why they mattered. Update
existing notes rather than duplicating; delete notes that prove wrong.

## "Open source" requirements need a license check, not a name check

When the requirement said *open-source* secrets manager, the obvious pick — HashiCorp
Vault — turned out not to qualify: it moved to BUSL 1.1 (source-available) in 2023.
OpenBao, the Linux Foundation fork under MPL-2.0, satisfies the requirement and stays
Vault-API compatible, so mature clients like VaultSharp still work. It mattered here
because a security-focused reviewer is exactly the audience that checks licenses; it
generalizes to any "must be open source" constraint — verify the current license, since
several infra staples (Vault, Terraform, Redis, Elasticsearch) have relicensed in
recent years. (See ADR-0010.)
