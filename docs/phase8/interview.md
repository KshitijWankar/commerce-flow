# Phase 8 interview explanations

These describe implemented mechanisms verified by [Phase 8 acceptance](completion.md): 361 .NET cases and 12 browser acceptance cases passed. Claims are limited to the recorded local SQL/RabbitMQ/simulator environment.

**Why keep Atomic?** It is the verified compatibility profile and a useful transaction boundary. Distributed is opt-in on a different dataset; a flag never silently transfers stock/payment authority.

**Why SQL Saga rather than one transaction?** Each owner commits only its local effects and messages. A durable coordinator tracks the business workflow, and compensation repairs partial completion. It cannot roll back another service's already committed transaction.

**What does exactly once mean here?** Delivery can duplicate. SQL inbox identity, business operation receipts, immutable agreement validation, locks and unique constraints aim for one local business effect under replay. They do not establish exactly-once networking or a real external payment provider's guarantees.

**Why authorize, commit stock, then capture?** A temporary authorization is not a charge. Stock must still be live when committed; only its durable result permits capture. Deadline/cancellation races can still require returning captured stock or refunding a captured charge.

**What if the process crashes after SQL commit but before ACK?** Broker redelivery meets the completed inbox/receipt and repeats no effect. A failure to persist retry state must leave the broker delivery unacknowledged.

**What if publication succeeds but its SQL marker is lost?** The lease expires and the exact stored envelope republishes. Mandatory routing and publisher confirms establish queue acceptance; they do not establish consumer completion. A lost-confirm gap remains safe through inbox/business deduplication.

**Why both transport and business IDs?** MessageId fences exact redelivery. A new MessageId for the same order/operation/kind must still hit the business receipt. Reusing either identity with changed customer/amount/lines is a conflict, not replay.

**Can a stale success resurrect cancellation?** Participant cancellation fences refuse late reservation/authorization/capture. The Saga ignores a different operation generation and cannot reach its terminal state until compensation evidence is complete. Revisioned projections reject older snapshots.

**Why not trust cached/projected stock?** It is useful for browsing. Only Inventory's owned SQL transaction can reserve all lines and write their ledger; no projection is authoritative at checkout.

**What if payment refunds but the result consumer is broken?** The Saga remains Compensating. A reconciler reads protected owned service evidence outside its SQL transaction, validates customer/agreement/totals, rechecks the operation under lock and closes only proven effects. Missing evidence reissues the exact original compensation.

**Why persist the retry budget?** Otherwise restart grants poison messages an unlimited new budget. Separate dispatch leases from eligibility; quarantine after the bounded budget, fix the fault, then use audited authorized replay retaining business identity.

**How do browser retries remain safe?** A user-bound encrypted command retains the original typed body and key. CSRF and backend role/ownership checks still apply. Pending 202 acceptance is displayed as pending; no timeout triggers an automatic new payment key.

**Where are the limits?** LocalDB uses one Windows principal, the local broker is one node, payment is simulation, snapshots/lists and retained receipts need measured scaling/retention work, and live data cutover is not automatic. Independent deployment is not proof of production HA or independently isolated production credentials.
