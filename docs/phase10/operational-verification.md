# Distributed operations and delivery evidence

Status: local operational verification passed on 2026-11-30; **Phase 10 remains incomplete**. The user explicitly deferred image remediation until final acceptance and authorized isolated local tests using retained images. The image security gate remains **BLOCKED**. These results authorize no public deployment, registry publication or candidate promotion. Payments and notifications remain simulations.

## Verified local checkpoints

| Check | Actual result / evidence under `artifacts/phase10/` |
|---|---|
| Original Windows acceptance | Preserved 422/422 .NET and 15/15 browser evidence; no historical verifier or full Windows suite rerun |
| Distributed Linux containers | Nine healthy containers; four owner migrations and actual cross-owner/DDL denial checks; authenticated readiness and normal private-CA TLS |
| Ingress and restart | Nine HTTPS/auth/CSRF/proxy/internal-route checks and three catalog-preserving restarts; `distributed-aac4f1edc8314b02b518a36dadcb8e1b/container-ingress-restart.json` |
| Established packaged browser scenarios | 5/5 passed, zero failed/skipped; original broker-recovery, refund/ownership/CSRF, compensation/settlement, contention and expiry assertions/deadlines; `packaged-browser-adeda2abbaa747bca7a37a0ac6545724/`; temporary acceptance CA removed |
| Additional HTTP recovery | 14 checks passed through real MVC forms and SQL-backed services; `distributed-http-d32b1f48dc1049ff8f58ec4be7d934d4/summary.json`; these are additional HTTP checks, not browser identities |
| Persisted financial/inventory invariants | 10 orders, five successful captures, three refunds and 15 notices; zero wrong capture/refund amounts, duplicate payments/refunds, stock movement discrepancies or pending notification intents; all three messaging owners had zero incomplete inbox/unpublished outbox rows |
| Original-message replay | 81 original published messages republished over normal TLS with publisher confirms and mandatory routing; live consumers drained; exact HMACs unchanged across all 58 user tables/four owners; `distributed-aac4f1edc8314b02b518a36dadcb8e1b/replay-summary.json` |
| Distributed cold recovery | Four CHECKSUM/COPY_ONLY backups verified; 20 volumes restored only into a new project; all 58 tables matched before and after workers resumed; `cold-restore-summary.json` and its two comparisons in the same directory |
| Forced replay after recovery | The same 81 messages republished against restored consumers; queue drain, SQL invariants and all 58 table HMACs passed again; `restored-replay-summary.json` |
| Compatible API image rollback | Distinct A→B→A image IDs; three real logins and 12 auth/role/CSRF route checks; all 58 table HMACs unchanged on B and after rollback; original image selected and owned project stopped; `compatible-rollback-8a3e37ec78f8487aad64a6a64fc4c6e4/` |
| CI/configuration semantics | Pinned/hash-verified actionlint 1.7.12 accepted the final workflow; four Compose overlays validated without starting services; `workflow-final-validation.json`, `ci-config-26f14c72a3754acc9e4b5effabe74f1d/` |
| Linux deployment contracts | 17/17 passed in a restricted SDK container: Ubuntu 24.04.5, PowerShell 7.6.9, .NET 10.0.14; no network, Docker socket or private state mounts; zero Docker calls reached by denial guards; `linux-contracts-8a6b53b298364cf68df30fed84b6e3aa/` |
| Hosted Linux acceptance | **Unverified / externally blocked:** fresh repository read succeeds, workflow path returns 404 on remote `master`; `hosted-ci-independent-20261130.json` |

The browser host was Windows Edge, exercising Linux application containers. The 17 Linux contracts are not the 422-case Linux baseline or hosted browser parity. The existing accepted Windows identities are not added again to produce inflated unique-test totals.

## Scope of rollback

A is the retained API image `sha256:c78f9b2d491ba081b5a9286d49f0905e21eef1c69a93ffe8f51975af282ea30e`; B is the already-built .NET 10 Azure Linux candidate `sha256:6557e0d53ed54d8dc46e6dbfa530d63013401d79092250c2d216390104551751`. Only the API image changed; the remaining service images/configuration stayed fixed. This verifies a compatible packaging-image rollback, not a downgrade across future breaking application/schema versions.

B was selected only through an isolated lab override, never a default/release tag. Its base has clean scanner evidence, but whole-application image security acceptance was not inferred from that result. No migration, down migration, SQL restore or volume deletion was used for A→B→A. Every Up ran the existing schema/permission gate before ingress. Authenticated customer access, forbidden administrator access, anonymous API denial and CSRF rejection passed on both images and rolled-back A. Original image selection and owned shutdown were verified.

## Recovery method and privacy

Snapshot captures each owner's user tables in deterministic primary-key order, emitting row counts and keyed HMACs. Raw Identity, address, payment and private notification rows stay in process memory. Replay selects retained published outbox bodies into ACL-protected `.local` inputs, reuses original message/operation identities and publishes through the real broker. Bodies, broker credentials and signing material never enter public artifacts or command arguments.

The restored broker/SQL/material/key/private-mail volumes preserve receipt and encryption identities. SQL snapshots include inbox/outbox, business receipts, Sagas, financial records, stock movements, notification intents and notice deduplication rows. Forced replay was tested both before and after volume recovery; the generic comparison helper's `PostResumeReplayVerified=false` is not a replay assertion. The dedicated `replay-summary.json` and `restored-replay-summary.json` supply the publisher/consumer/invariant evidence.

Source project: `commerceflow-acceptance-aac4f1edc8314b02b518a36dadcb8e1b`. Restored project: `commerceflow-restore-bfa9e0139d36420489a6a564b680bde2`. Both were stopped after their checks, with all volumes/keys/backups retained. Original Atomic checkpoints and unrelated containers were untouched.

Two unsuccessful additional HTTP attempts are retained. The first combined an API cold restart with a paused broker and did not observe AwaitingPayment; its persisted order was Failed with the unchanged 120-second reservation. The second reached Refunded and SQL retained Refunded after restart, but its authenticated HTTP poll did not finish. The successful probe waits for container health and performs fresh authentication after API restart. This is not a claim that either observation proves a specific timeout root cause. No established test assertion/deadline was changed.

## Resource observation

`resources-1331e769ffc3437ca3688477e2772781.jsonl` is an actual nine-container startup point sample: **1,387.95 MiB (about 1.36 GiB)** summed Docker-reported usage, including SQL 711.8 MiB and RabbitMQ 191.4 MiB. It excludes host/VM/browser/cache overhead and is not a peak, throughput, capacity or performance benchmark. Earlier Atomic 904.32 MiB evidence remains separate.

Windows free RAM fell to about 550 MiB during initial Distributed startup. Browser launch was held until headroom recovered above 2 GiB. Hosts start sequentially; application images were not rebuilt during these operational checks. Replay compilation happened only after workers were quiesced; archive/restore, replay, rollback and Linux contracts ran sequentially. No unrelated processes or Docker resources were stopped.

## Resume and reproduction

The private pointers `.local/phase10-distributed-current.json`, `.local/phase10-distributed-restore-current.json` and `.local/phase10-replay-current.json` retain the exact lab identities and inputs. Do not delete/replace them to rerun accepted work. For an explicitly authorized local inspection of the retained source lab:

```powershell
# Ensure the restored project stays stopped; ingress is intentionally loopback-only.
./scripts/phase10-distributed-lab.ps1 -Action Resume
# https://localhost:7443/ ; provision an operator-owned administrator privately if needed.
./scripts/phase10-distributed-lab.ps1 -Action Stop
```

For a new reviewed rehearsal, the implementation entry points are `phase10-distributed-lab.ps1`, `phase10-distributed-http.py`, `phase10-distributed-data.py`, `phase10-distributed-recovery.ps1` (PrepareReplay → Replay → ColdRestore → Replay -Restored) and `phase10-compatible-rollback.py`. The independent replay probe is under `infra/verification/CommerceFlow.ReplayProbe`; it reuses the already audited RabbitMQ.Client assembly without changing solution/application code. These are additional Phase 10 operations, not historical Phase 1–9 verification entry points.

## Remaining acceptance

Keep image security **BLOCKED** until every required artifact passes the unchanged all-severity scanner gate. Keep hosted/Linux baseline parity unverified until the reviewed workflow and implementation are published and a matching hosted run passes. Publication was not performed: the readable remote README still describes the old Phase 5 checkpoint and the Phase 10 workflow is absent. Merely linting a workflow or testing Linux containers locally does not establish hosted execution. [Security triage](image-security-triage.md), [full verification status](verification.md), [deployment instructions](deployment.md).

The independent checkpoint is sealed in `artifacts/phase10/independent-acceptance-20261130/summary.json`, including hashes of the actual component reports. Sanitized replay coverage confirms reserve, commit, capture and cancel/refund command types among the 81 originals; no bodies are included. Windows deployment contracts passed 17/17 again after the final driver edits, and the sealed 422-case source/binary/result fingerprint still matched.

On returning to final security work, the final capacity check measured **1,739.66 MiB free**, below the scanner's unchanged 2,048 MiB minimum, despite all owned labs being stopped. `final-gate-capacity.json` records this blocker. No new image rebuild/scan was started at that boundary. Allow roughly 2.5 GiB free before resuming the already-built API scan; do not repeat the completed operational work. SQL's three embedded-Go High occurrences still require a supported patched vendor artifact; OS-only package updates cannot remove that blocker. No full final acceptance or Phase 10 completion is claimed.
