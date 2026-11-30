# Image security gate: unresolved release blocker

Execution policy update, 2026-11-30: the user explicitly deferred image remediation until final acceptance and authorized isolated local operational tests with retained images. The former test-sequencing hold below is superseded for those tests only. Distributed recovery/replay and packaging-image rollback now have [actual local evidence](operational-verification.md). No CVE, severity threshold, release requirement or promotion restriction is waived; image security remains **BLOCKED**.

The baseline 2026-11-30 Trivy run scanned the existing six application images, SQL Server, Redis, RabbitMQ and operator, generated ten CycloneDX SBOMs and **failed** the configured vulnerability gate. That evidence remains unchanged. Subsequent remediation candidates below are separate artifacts; they have not been promoted. No finding was ignored, no severity threshold was reduced and no database/volume was changed.

Evidence: `artifacts/phase10/image-scans-20261130/{status,image-manifest,triage-summary}.json`, the ten `*-vulnerabilities.json` reports and ten `*-sbom.cdx.json` files. `Complete=true` means coverage completed; **Passed=false** means the security requirement did not pass.

| Image | Reported occurrences | High | Medium | Low | Unknown | Entries with a reported fixed version |
|---|---:|---:|---:|---:|---:|---:|
| Each of API, Web, Gateway, Inventory, Payments, Notifications and operator | 24 | 0 | 18 | 6 | 0 | 0 |
| SQL Server | 206 | 3 | 181 | 20 | 2 | 141 |
| Redis | 213 | 51 | 71 | 76 | 15 | 3 |
| RabbitMQ | 36 | 0 | 31 | 5 | 0 | 13 |

Across ten images there are **623 package/image finding occurrences covering 168 distinct CVE identifiers**, including 54 High occurrences. Counts repeat an identifier when it affects several packages/images; they are not 623 distinct vulnerabilities or proof that every finding is reachable through the application. The raw reports and image-specific SBOMs retain that distinction.

The application/operator reports concern Ubuntu packages, rather than a finding in the published .NET dependency closure. Examples include util-linux packages and ICU. Ubuntu currently lists Noble as vulnerable for [CVE-2026-76642](https://ubuntu.com/security/CVE-2026-76642) and [CVE-2025-5222](https://ubuntu.com/security/CVE-2025-5222). For the latter, Ubuntu describes an issue in the `genrb` command-line tool: an artifact-specific assessment of whether that executable is shipped is warranted before treating a library-source-package match as reachable. No automatic exception or “not affected” conclusion has been applied here.

SQL Server's report also includes vendored Go components and OS packages with reported fixes. Redis and RabbitMQ have their own report sets; repairing only the application images cannot make the overall gate pass. Non-root users, read-only application filesystems, dropped capabilities, private networking and simulated workloads reduce exposure but do not replace remediation or turn these reports into a clean scan.

## Vendor artifact check

Read-only registry inspection on 2026-11-30 confirmed that the selected ASP.NET `10.0.15-noble`, SQL Server `2025-latest`, Redis `8.10.3` and RabbitMQ `4.3.7-management` tags still resolve to the already recorded digests. See `artifacts/phase10/vendor-tag-review.json`. Pulling/rebuilding those exact artifacts again would not remediate these reports. Other versions/platform variants were not certified by this check.

Remediation requires reviewed updated vendor artifacts, or a separately reviewed minimal/patched image baseline, followed by rescanning and compatibility verification. Packages with available fixes should be assessed for an official rebuilt image; modifying SQL Server's packaged OS/toolchain or changing the runtime distribution must retain SQL/TLS/globalization support, exact image provenance and the existing migration/data recovery guarantees. Do not retag a locally modified image as an official vendor digest, install unreviewed packages into running containers, waive all unfixed CVEs or reduce the scanner threshold to manufacture acceptance.

Until this gate is resolved, image-dependent final acceptance, deployment promotion, Distributed recovery/rollback sign-off and overall Phase 10 completion remain blocked. Prepared test tooling is not a passing deployment claim. Existing retained databases, volumes and backups remain available for the eventual rehearsal.

## Root-package and layer attribution

`artifacts/phase10/remediation/baseline-attribution/{layers-and-packages.json,findings.csv,summary.json}` maps every baseline occurrence to its SBOM source package, binary package, installed/fixed version, scanner target, compressed layer digest, filesystem DiffID and actual image history. All **623/623 occurrences are inherited from vendor layers**, with no unresolved attribution or finding in a CommerceFlow-added layer. This establishes provenance, not reachability or an exemption.

The seven application/operator reports share vulnerable Ubuntu layer index 0, DiffID `sha256:2dbe8c98febd7694a110964da523db76d0540c7a6477b38c2f25122d81b5b24a`. Redis's 51 High occurrences group by source package: util-linux 36, acl 1, sqlite3 3, openssl 4, systemd 2, ncurses 3, libzstd 1 and perl 1. The three SQL High occurrences are Go `stdlib` in vendor installation layer index 1, DiffID `sha256:326f5b7ed83e70c38c845b872fb5a3fdc789f282bc5ed0fd3e3b33054dbcdc73`. The CSV contains exact per-occurrence layers and available patch versions for all severities.

## Reviewed remediation candidates

Candidates use separate `phase10-remediation` tags. Existing `phase10-local` images, pinned SQL selection, Compose defaults, material/key volumes and backups remain unchanged. Registry manifest resolution and candidate reports are retained under `artifacts/phase10/remediation/`. Local image IDs are recorded independently of official registry digests; a derived image is never represented as an official artifact.

| Candidate | Actual result | Remaining work |
|---|---|---|
| Redis 8.10.3 Alpine, original vendor image | Complete scan/SBOM: 11 findings, zero High | Superseded only for evaluation by the patched candidate below |
| Redis 8.10.3 Alpine + exact OpenSSL/zlib fixes | **Complete scan/SBOM: zero vulnerabilities**; user `999:999` | TLS/ACL, client compatibility and interruption checks before promotion |
| ASP.NET 10.0.15 Resolute chiseled-extra | Complete scan/SBOM: 3 Medium findings, all CVE-2026-107493, no reported fixed version | Rejected as a clean baseline; retained evidence |
| ASP.NET 10.0.15 Azure Linux 3 distroless-extra | **Complete scan/SBOM: zero vulnerabilities**; user `1654` | Built application images must independently pass scanning and compatibility |
| API on the clean Azure Linux base | Canonical multi-stage Dockerfile built successfully | Initial scan and separate retry stopped before execution: 651,304,960 and 1,944,330,240 available host bytes versus 2 GiB required |
| Other five application hosts and operator | Dockerfiles adapted to the same pinned distroless base | Sequential builds, individual scans and runtime compatibility pending |
| RabbitMQ 4.3.8 management-Alpine | Official supported patch tag/digest resolved | Pull, scan, UID/material compatibility and broker verification pending |
| SQL CU11 + scanner-listed OS fixes | Explicit OS-only candidate Dockerfile prepared | Build/repository availability, rescan and SQL compatibility pending; vendor Go findings remain |

The initial Azure Linux scan also stopped at its memory preflight; its separate retry actually completed and passed. These stopped attempts are not counted as scans. Evidence directories: `redis-alpine-audit`, `redis-patched-audit`, `aspnet-resolute-base-audit`, `aspnet-azurelinux-base-retry-audit`, `api-audit`, `api-retry-audit`; build logs retain their actual outcome.

### Exact provenance and changes

- Official Redis `8.10.3-alpine` digest: `sha256:7958cfbb9d152f87dadfbc89f1b0b15938f0b81ff8982feb327476f4911935c3`. `infra/images/redis/Dockerfile` installs only scanner-identified fixes verified against the signed Alpine 3.23 repository: `libcrypto3=3.5.9-r1`, `libssl3=3.5.9-r1`, `zlib=1.4-r0`. The scanned derived image ID is `sha256:33818ae99de2488e68064a719912d4df57ea34f5c208c3c6d444f32c7485248e`. Redis remains 8.10.3. Supported variants: [official Redis images](https://hub.docker.com/_/redis).
- Official ASP.NET `10.0.15-azurelinux3.0-distroless-extra` digest: `sha256:da893b71661abc2dad782fac22d084db80a86dd7916e60d3e8fea3ffbdbbcee4`, linux/amd64 manifest `sha256:f1a645cf12d4be6bece729b6e86a52503472dfa9f83289e96cc0efac1340243e`. `aspnet-azurelinux-manifest.json` retains registry provenance; the audit verifies pulled RepoDigests and RootFS DiffIDs. The extra variant retains ICU, timezone and OpenSSL support. Runtime images have no shell/package manager: writable directory creation now occurs in the SDK stage and directories are copied with UID/GID 1654 ownership. No application source, API contract or .NET major/version changed. [Microsoft supported variants](https://github.com/dotnet/dotnet-docker/blob/main/README.aspnet.md), [runtime dependency recipe](https://github.com/dotnet/dotnet-docker/blob/main/src/runtime-deps/10.0/azurelinux3.0-distroless-extra/amd64/Dockerfile).
- RabbitMQ `4.3.8-management-alpine` digest: `sha256:bb67f8a77c1adc0bac44862317184b5eb7e48a41d8b458cd2cb7cd7a1aba54f8`. This is a supported 4.3 patch update, not an unreviewed major upgrade. A resolved tag is not a clean scan. [RabbitMQ release support](https://www.rabbitmq.com/release-information).
- SQL `2025-CU11-ubuntu-24.04` still resolves to original `sha256:05644dad1266ca3d445d1e8f6d2ebb9a6a03df9a39376e0f7b48917356dca9d9`. Pulling it again would retain the same binaries. `infra/images/sql/Dockerfile` proposes 15 exact OS package upgrades addressing the 141 baseline occurrences with OS fixes. Those versions remain subject to a successful signed-repository build and subsequent scan; **no SQL fix is claimed**. [Microsoft SQL release information](https://learn.microsoft.com/en-us/troubleshoot/sql/releases/download-and-install-latest-updates).

### SQL vendor-binary blocker and residual risk

The exact 206 SQL occurrences (84 distinct CVEs), source/binary packages, installed and available patch versions, artifact paths, layers, exposure assessment, mitigation and residual risk are recorded in `artifacts/phase10/remediation/sql-baseline-risk-register.csv`. Rows with empty `AvailableFix` have no fix reported by this scan. Other rows must be remediated and rescanned; they are not classified as unfixable merely because the current vendor image is vulnerable.

| CVE | Embedded component / affected artifacts | Reported fix | Exposure and residual risk |
|---|---|---|---|
| **CVE-2026-111943 (High, 3 occurrences)** | Go stdlib 1.27.2 in `/opt/mssql-extensibility/bin/launchpad`, `/opt/mssql/bin/launchpadd`, `/opt/mssql/bin/setnetbr` | Go 1.27.3 or 1.26.10 | `crypto/x509` certificate verification lacks the updated compromised-intermediate denylist. A supported vendor rebuild of these embedded binaries is required; no fixed SQL artifact was identified. Exact application reachability is unproven. |
| CVE-2026-97054 (Medium, 3 occurrences) | Go stdlib 1.27.2 in the same three artifacts | Go 1.27.4 or 1.26.11 | Embedded vendor implementation remains affected according to scanner evidence; installing a separate Go toolchain does not repair it. |
| CVE-2026-39824 (Unknown, 2 occurrences) | `golang.org/x/sys` v0.25.0 in `launchpadd` and `setnetbr` | v0.44.0 | A vendor rebuild with the patched module is required; severity Unknown is still included in the unchanged gate. |

The High advisory concerns [Go certificate verification](https://pkg.go.dev/vuln/GO-2026-6809). SQL is private, TLS-enforced and runs as UID 10001; application runtime principals have scoped DML privileges, and CommerceFlow does not use external-script features. These reduce exposure but do not prove the helpers unreachable or remove the vulnerable code. No binaries, build metadata or scanner records are stripped. OS-only patching cannot close this vendor-binary blocker. The all-severity security gate stays failed; this is an explicit residual risk, **not a waiver**.

## Safe continuation on the 16 GiB host

Do not rerun the accepted 422 .NET / 15 browser suites or the historical Phase 1-9 scripts for packaging-only work. The accepted .NET input/result fingerprint was checked again successfully after these Dockerfile edits. Build and scan one image at a time; retain failed attempts and select a new audit output directory for retries. At least 2 GiB host RAM must be available before starting a scan/build. The API scan stopped safely when headroom fell below that threshold; no scanner result exists for that image yet.

Once capacity is available, scan the already built API without rebuilding it:

```powershell
$image = docker image inspect commerceflow/api:phase10-remediation --format '{{.Id}}'
$apiAudit = 'artifacts/phase10/remediation/api-retry-' + [Guid]::NewGuid().ToString('N') + '-audit'
python scripts/phase10-audit-image.py $image api $apiAudit
```

The host briefly reported 2,076 MiB free, but the retry's authoritative process-level preflight found only 1,944,330,240 bytes available and safely stopped. Allow extra headroom (about 2.5 GiB free before invoking PowerShell/Python) rather than repeatedly retrying at the boundary or lowering the guard. The later point observation of 1,942 MiB is retained in `host-memory-checkpoint.json`; it measures host free memory, not Docker application consumption.

Then build/scan remaining .NET candidates sequentially (stops on a failed scan or insufficient memory):

```powershell
./scripts/phase10-build-candidates.ps1 -Service web,gateway,inventory,payments,notifications,operator
```

Focused Redis compatibility uses only a clean candidate image, fresh ACL credentials and a new disposable loopback-bound container; it creates/removes no volumes. The existing private CA/Redis certificate is read without modifying the source state. This seven-check probe covers TLS, ACL boundaries and cache reconnect after restart; it does not replace SQL-backed distributed invariants or browser acceptance:

```powershell
$lab = Get-Content .local/phase10-current.json -Raw | ConvertFrom-Json
python scripts/phase10-redis-candidate.py $lab.StateDirectory artifacts/phase10/remediation/redis-patched-audit
```

Evaluate the remaining dependency candidates separately; neither command starts the application stack or mounts an existing database volume. Run each build/pull and scan sequentially with the same memory headroom. The SQL audit is expected to continue reporting the embedded Go findings even if the OS fixes build successfully:

```powershell
$rabbit = 'rabbitmq:4.3.8-management-alpine@sha256:bb67f8a77c1adc0bac44862317184b5eb7e48a41d8b458cd2cb7cd7a1aba54f8'
docker pull $rabbit
if ($LASTEXITCODE -ne 0) { throw 'RabbitMQ pull failed' }
python scripts/phase10-audit-image.py $rabbit rabbitmq-alpine artifacts/phase10/remediation/rabbitmq-alpine-audit

# Only after the previous scan process has exited:
docker build --progress plain -f infra/images/sql/Dockerfile -t commerceflow/sql:phase10-remediation .
if ($LASTEXITCODE -ne 0) { throw 'SQL OS candidate build failed; retain the failing package/repository evidence' }
$sql = docker image inspect commerceflow/sql:phase10-remediation --format '{{.Id}}'
python scripts/phase10-audit-image.py $sql sql-os-patched artifacts/phase10/remediation/sql-os-patched-audit
```

Retain all reports if a scanner exits nonzero; findings are a failed security gate, not an infrastructure success. Review RabbitMQ Alpine's UID and material ownership before any runtime use. A derived SQL candidate must retain separate provenance and must not be passed through the deployment script's official-Microsoft-only SQL digest validation.

Do not promote clean individual candidates as proof of the full ten-image gate. Keep the root-only, network-isolated `prepare` helper's existing Ubuntu image in the dependency coverage review as well: changing application runtimes alone does not repair that helper. Promotion must select a scanned shell-capable preparation image and verify owner-copy/permission behavior. Complete RabbitMQ/SQL remediation and affected runtime checks first. Only after the complete security gate passes should Distributed recovery/replay, compatible-image rollback and Linux CI acceptance proceed. Hosted execution additionally requires publishing the reviewed workflow; it is absent from the currently readable remote default branch.
