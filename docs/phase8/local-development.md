# Phase 8 local configuration and migration

Keep Atomic/Local as the existing default. Continue using its existing Visual Studio startup projects and database. No broker is required for Atomic and no existing browser session convention is replaced.

## Optional Distributed profile
Use separate fresh databases named CommerceFlowDistributed, CommerceFlowInventory and CommerceFlowPayments. The prefix/profile guards prevent accidental cross-profile use; they do not substitute for production SQL principals. Keep the existing notification database/profile independent. Do not point Distributed at CommerceFlow or copy live financial/stock records into it.

For a normal demo, retain one persistent RabbitMQ vhost and named volume, stable machine/user signing keys and the same owned databases across restarts. The acceptance script creates and removes its own isolated fixture; do not use those disposable credentials/volumes for retained demo orders.

1. Configure generated non-guest CF_RABBIT_USER and CF_RABBIT_PASSWORD in your PowerShell environment, then start `docker compose -p commerceflow-development -f infra/rabbitmq/compose.yml up -d --wait`. Retain this project's broker-data volume. Stop it before comprehensive verification because the isolated verifier also needs ports 18872/18873.
2. Through the loopback RabbitMQ administration interface, create a dedicated commerce vhost and setup/runtime users. Runtime configure permission is `^$`; write is `^cf\.<owner>\.v1$`; read is `^cf\.(ordering|inventory|payments)\.v1$|^cf\.<owner>(\.error)?$`, replacing owner with ordering, inventory or payments. Setup has topology administration privileges only for that vhost. Never give setup credentials to a service.
3. Set CF_BROKER_PROVISION_URI to the setup user's AMQP URI including that vhost, run `dotnet run --project tools/CommerceFlow.BrokerSetup`, then remove the setup secret from the shell. This provisions durable quorum work/error queues, producer exchanges and explicit bindings. Each service gets its own runtime URI through user secrets/environment variables.
4. Configure the following per startup project. Generate independent base64 signing keys with at least 32 random bytes. Do not paste actual values into tracked appsettings or launchSettings.

| Host | Required settings |
|---|---|
| CommerceFlow.API | Commerce:ProcessingProfile=Distributed; ConnectionStrings:CommerceFlow (Distributed database, Windows integrated auth); Jwt:SigningKey; RabbitMQ:ConnectionUri (ordering); Services:inventory:BaseUrl=https://localhost:18845/; Services:payments:BaseUrl=https://localhost:18846/; Services:inventory:SigningKey; Services:payments:SigningKey |
| CommerceFlow.Inventory.API | ConnectionStrings:Inventory; Services:inventory:SigningKey (same inventory machine key held by caller); RabbitMQ:ConnectionUri (inventory) |
| CommerceFlow.Payments.API | ConnectionStrings:Payments; Services:payments:SigningKey; RabbitMQ:ConnectionUri (payments); Development environment for simulator |
| CommerceFlow.Web | Commerce:ProcessingProfile=Distributed; CommerceApi:BaseUrl pointing to the Distributed Commerce API |

Use `Server=(localdb)\MSSQLLocalDB;Database=<owned-name>;Integrated Security=true;Encrypt=true;TrustServerCertificate=true` for this local Windows SQL profile. The SQL trust setting is local-development only. HTTPS between application services keeps normal certificate validation; trust the development certificate using `dotnet dev-certs https --trust`.

5. Apply each context's migrations using its owning startup project (same commands emitted by verify-phase8.ps1): CommerceFlowDbContext with Infrastructure/API, InventoryDbContext with Inventory.Infrastructure/Inventory.API, PaymentsDbContext with Payments.Infrastructure/Payments.API. No host migrates another owner's database.
6. Run the core setup command `dotnet run --project src/CommerceFlow.API --no-launch-profile -- --environment Development --seed=true` under its Distributed settings. Seed writes catalog plus provisioning outbox, not owned stock. Administrator provisioning retains the existing explicit environment-secret setup command. Do not use Atomic --seed-demo with Distributed.
7. In Visual Studio multiple startup projects, launch Inventory.API, Payments.API, API and Web with the configured ports/HTTPS. Provisioned catalog availability arrives asynchronously. Start an order, explicitly choose a simulator outcome and observe its phase before fulfillment/refund.

Messaging:Enabled=false is limited to Development HTTP/security test hosts that intentionally never start transport. It is not a fallback for a missing broker and is never used by complete acceptance. Commerce:ReservationLifetime defaults to 00:10:00 and is server-only, bounded 00:00:30 to 00:10:00; do not shorten live deadlines to make demonstrations appear faster. Existing accepted orders retain their persisted deadlines.

## Upgrade/cutover rules
Forward migrations add tables/columns/indexes without removing existing business history. Payments WorkflowAuthority records a CLR type move without changing tables. Test-generated databases can be dropped only after their prefix/identity/connection guards pass. No verification command performs a live dataset ownership cutover.

For a future real cutover: pause new admission, finish/reconcile in-flight orders, take consistent owner exports, retain IDs/reservation/ledger/payment/refund/receipt history, compare per-order and aggregate balances, provision distinct SQL principals, switch a single writer authority, then resume and monitor. Back up and rehearse before separately approving destructive cleanup. If a Distributed release fails, stop admission and restart/reconcile its same Saga/queues/databases; switching its orders to Atomic or clearing a broker volume is not recovery.
