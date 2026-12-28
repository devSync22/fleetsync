# FleetSync — Database Migration Workflow

## Purpose

FleetSync uses Entity Framework Core migrations to manage PostgreSQL database schema changes through version-controlled files.

## Architecture

- DbContext: `FleetSync.Infrastructure.Persistence.FleetSyncDbContext`
- Migration project: `FleetSync.Infrastructure`
- Startup project: `FleetSync.Api`
- Migration directory: `Persistence/Migrations`
- Database provider: Npgsql / PostgreSQL

### Module contexts

Each backend module has its own DbContext, schema and migrations history table.

| Module | DbContext        | Migration project                           | Schema | Migration directory                     |
| ------ | ---------------- | ------------------------------------------- | ------ | --------------------------------------- |
| Auth   | `AuthDbContext`  | `src/Modules/Auth/FleetSync.Modules.Auth`   | `identity` | `Infrastructure/Persistence/Migrations` |
| Orders | `OrdersDbContext` | `src/Modules/Orders/FleetSync.Modules.Orders` | `orders` | `Infrastructure/Persistence/Migrations` |
| Fleet  | `FleetDbContext` | `src/Modules/Fleet/FleetSync.Modules.Fleet` | `fleet` | `Infrastructure/Persistence/Migrations` |
| Trips  | `TripsDbContext` | `src/Modules/Trips/FleetSync.Modules.Trips` | `trips` | `Infrastructure/Persistence/Migrations` |
| Reports | `ReportsDbContext` | `src/Modules/Reports/FleetSync.Modules.Reports` | `reports` | `Infrastructure/Persistence/Migrations` |
| Payments | `PaymentsDbContext` | `src/Modules/Payments/FleetSync.Modules.Payments` | `payments` | `Infrastructure/Persistence/Migrations` |
| Notifications | `NotificationsDbContext` | `src/Modules/Notifications/FleetSync.Modules.Notifications` | `notifications` | `Infrastructure/Persistence/Migrations` |
| Chat   | `ChatDbContext`  | `src/Modules/Chat/FleetSync.Modules.Chat`   | `chat` | `Infrastructure/Persistence/Migrations` |
| Email  | `EmailDbContext` | `src/Modules/Email/FleetSync.Modules.Email` | `email` | `Infrastructure/Persistence/Migrations` |

Always pass `--context` and the module's `--project` when running `dotnet ef`
for a module. Example:

`dotnet ef migrations add <Name> --project apps/api/src/Modules/Auth/FleetSync.Modules.Auth --startup-project apps/api/src/FleetSync.Api --context AuthDbContext --output-dir Infrastructure/Persistence/Migrations`

## Local prerequisites

- .NET 10 SDK
- Repository-local `dotnet-ef` tool
- No database is needed to **create** a migration (`migrations add` works with the design-time factories)
- To **apply** one: the team's Supabase database (only from `main`, ADR-0003) or an optional local PostgreSQL
- Valid database connection configured in API User Secrets
- `Development` environment configured

## Restore tools

Run from the repository root:

`dotnet tool restore`

## Generate a migration

After changing an approved entity or its EF Core configuration, use `dotnet ef migrations add` with the Infrastructure target project, API startup project and explicit DbContext.

Use a descriptive name such as `AddVehicleManagement`.

## Review the generated migration

Review:

1. The generated `Up()` operations.
2. The generated `Down()` operations.
3. Keys, foreign keys and indexes.
4. Nullable and non-nullable column changes.
5. Potential data loss.
6. The updated model snapshot.

## Apply locally

Run `dotnet ef database update` with Infrastructure as the target project and API as the startup project.

Never apply changes to a shared or production database without approval.

### Apply as the API's database user

There is no roles or grants script: the API's database user gets its rights on each module schema by **owning** it.
A migration creates its schema, tables and sequences owned by whoever runs `dotnet ef database update`, so always run
it with the **same connection string the API uses** (the `ConnectionStrings:FleetSyncDatabase` user secret locally,
e.g. user `fleetsync`; the API's user on Supabase and Azure). Applied as another role (for example `postgres`), the
API then fails with `42501: permission denied for schema <name>`.

To repair a schema created by the wrong role, run as a superuser or the current owner (replace `payments` and the
object names with the schema's own; list them with `\dt payments.*` and `\ds payments.*`):

```sql
BEGIN;
ALTER SCHEMA payments OWNER TO fleetsync;               -- the API's database user
ALTER TABLE payments."Payments" OWNER TO fleetsync;
ALTER TABLE payments."PaymentNotifications" OWNER TO fleetsync;
ALTER TABLE payments."__EFMigrationsHistory" OWNER TO fleetsync;
ALTER SEQUENCE payments.payment_number_seq OWNER TO fleetsync;
COMMIT;
```

Indexes follow their table. Don't use `REASSIGN OWNED BY postgres`: it would move everything that role owns in the
database, not just one schema.

The shared Supabase development database receives migrations **only from `main`**, applied by **Thamod, Senuth or
Prasad** (ADR-0003). Production (Azure Database for PostgreSQL) follows its own approved deployment process.

## Check migration status

Use `dotnet ef migrations list` to inspect known migrations.

Use `dotnet ef migrations has-pending-model-changes` to detect model changes not represented by the latest migration.

## Team Rules

- Commit migration files with the feature that requires them.
- Never commit database credentials.
- Do not manually delete a migration's snapshot.
- Do not edit a migration already applied to shared environments.
- Avoid direct schema changes outside EF Core migrations.
- Review generated SQL before production deployment.
- Do not automatically apply migrations on API startup.

## Initial Baseline

`InitialBaseline` establishes the EF Core migration history without creating business tables.

Business tables will be added through feature-specific migrations.
