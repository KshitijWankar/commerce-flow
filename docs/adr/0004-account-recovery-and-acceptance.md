# ADR 0004: Framework recovery and evidence-based phase gates
Status: Accepted and verified. Latest Phase 3 normal-terminal evidence is 110/110 passed, including all six completion SQL tests; see phase-3-completion.md.

The initial 101-test run verified Identity/JWT and protected administration but omitted the promised password-reset flow. Do not equate a green test count with feature completeness or silently waive a phase gate.

Use Identity/Data Protection reset tokens with a 15-minute lifespan and environment-separated purposes. Deliver only through a local private mail simulation in Development; never return/log tokens. Production recovery is unavailable until a delivery adapter exists. A valid reset changes the stamp, revokes old sessions, clears lockout and commits an audit row with the password change.

Expose category rename/unused removal and versioned variant creation/retirement under existing administrator policies. Keep stable slugs and historical rows. Use a non-null SQL rowversion for categories and verify upgrades with preexisting data.

Consequences: local recovery can be demonstrated without paid infrastructure, but there is no production mail durability guarantee. Tests must cover invalid/expired/reused/cross-account tokens, delivery privacy, disabled/locked accounts and persistent management consistency. Phase 4 waits for those SQL reports. API contracts are maintained in Markdown; generated OpenAPI/interactive exploration remains later tooling rather than being misrepresented as present.


