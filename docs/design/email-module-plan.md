# Email Management System — requirements and architecture

Status: **Built (slice 1)** · Owner: Arawindi (Email Management, KAN-92) · KAN-354, KAN-355, KAN-357 · 2026-12-14, updated 2026-12-24

Transactional SMTP email delivery, template rendering, attachment handling, delivery logging, and automatic retries for FleetSync. It serves every module that sends external email (`Auth`, `Orders`, `Trips`, `Payments`, `Maintenance`, and `Notifications`) and provides Fleet Administrators with a delivery audit trail and manual retry controls.

> **As built (slice 1, KAN-357):** `FleetSync.Modules.Email` and `FleetSync.Modules.Email.Contracts` exist, with the
> `email` schema (migration `InitialEmailSchema`), the `/api/emails` endpoints (§8), the dispatch worker, and the Pickup
> and MailKit SMTP transports. The API starts in every environment with `Transport = "Pickup"` until SMTP settings are
> given (§4). Not built yet: no other module calls `IEmailService` (Auth and Orders still use their own pickup senders,
> §10), and the web screens are not connected. Sections below that say "proposed" describe the plan the build followed.

**Boundaries with sibling modules:**

- **Notifications (`FleetSync.Modules.Notifications`, KAN-349):** owns in-app inbox notifications and mobile Expo push delivery ([notifications-module-plan.md](notifications-module-plan.md)). Notifications does not render or send email; when another module calls `INotificationSender` with `NotificationChannels.Email`, Notifications hands email delivery off to `IEmailService`.
- **Internal Mail (`MAIL_MESSAGE` / `MAIL_RECIPIENT`, DI-25):** staff-to-staff inbox and compose inside FleetSync (`apps/web/src/features/mail`) remain a separate module. This document covers **external transactional email** (`Email Service` in [use-cases.md](use-cases.md)).
- **Existing temporary senders:** `Auth` (`IEmailSender` → `PickupFolderEmailSender`) and `Orders` (`IOrderEmailSender` → `PickupFolderOrderEmailSender`) currently write plain-text files to `App_Data/dev-emails/`. Both will route through `IEmailService` once implemented.

---

## 1. Scope and email triggers (KAN-354)

All transactional email use cases identified across [use-cases.md](use-cases.md), [auth-module.md](../runbooks/auth-module.md), [orders-module-plan.md](orders-module-plan.md), [trips-availability-plan.md](trips-availability-plan.md), and [trips-driver-module-plan.md](trips-driver-module-plan.md):

| Source module | Trigger / use case | Recipients | Sensitive / attachments |
|---|---|---|---|
| `Auth` | Email verification, password reset, staff activation link | Applicant / user (`To`) | Single-use tokens — **body redacted in logs** |
| `Auth` | Application received, customer/staff approval, rejection, profile-change decision | Applicant / user (`To`) | No token in body |
| `Orders` | *Send Fare Quotation Email* (`QT-yyyy-nnnn`) | Customer contact (`To`), optional coordinator (`Cc`) | Quotation summary (optional PDF later) |
| `Trips` | *Send Trip Detail Email to Customer* (`TripAssigned`), trip cancellation (`TripCancelled`) | Customer (`To`) via `INotificationSender` or `IEmailService` | — |
| `Trips` | *Send Trip Completion Email* (`TripCompleted`) | Customer (`To`) | Optional POD summary / link |
| `Payments` | *Send Payment Confirmation Email* | Customer (`To`) | Invoice PDF attachment (when invoicing is added) |
| `Maintenance` | *Send Upcoming Service Email Alert*, *Send Service Overdue Email Alert* | Fleet Administrator / Mechanic (`To` / `Cc`) | — |
| `Email` | Admin ad-hoc / test send (`POST /api/emails`, `POST /api/emails/test`) | `To`, `Cc`, `Bcc` | Optional file attachments |

---

## 2. Requirements (KAN-354)

### 2.1 Functional requirements

- **FR-EMAIL-001 — Multi-recipient addressing (`To`, `Cc`, `Bcc`):** Every message requires at least one `To` address and accepts zero or more `Cc` and `Bcc` addresses (optional display name + RFC-compliant email address). Addresses are trimmed, lowercased for deduplication, and capped per message (`Email:Limits:MaxRecipientsPerMessage`, default `50`). `Bcc` recipients must never be exposed in `To`/`Cc` headers or to other recipients.
- **FR-EMAIL-002 — Rich content and templates:** Supports plain-text body (`TextBody`), HTML body (`HtmlBody`), or both (multipart/alternative). Callers may supply either pre-rendered content (`Subject` + body) or a registered `TemplateKey` + `TemplateVariables` rendered server-side. At least one body representation or a valid `TemplateKey` is required.
- **FR-EMAIL-003 — File attachments:** Supports 0..N attachments per email with file name, MIME content type, byte length, SHA-256 checksum, and payload (inline bytes from callers or a `DocumentId` reference once Documents M10 exists). Enforces configurable per-file (`5 MiB`, matching `Auth:Documents:MaxFileSizeBytes`), total-payload (`10 MiB`), and attachment-count (`5`) limits; rejects dangerous executable MIME types/extensions.
- **FR-EMAIL-004 — Durable delivery log (`EmailLog`):** Every send request creates an `EmailLog` row in PostgreSQL (`email."EmailLogs"`) recording sender, `To`/`Cc`/`Bcc`, subject, source module, correlation reference, attachment metadata (`email."EmailAttachments"`), lifecycle status, attempt counter, timestamps, provider `Message-Id`, and sanitized error details.
- **FR-EMAIL-005 — Asynchronous dispatch and automatic retries:** Callers enqueue emails without blocking HTTP requests on SMTP network I/O. Transient failures (SMTP 4xx, socket timeout, DNS/TLS handshake failure) transition the row to `retrying` and schedule an exponential backoff retry up to `MaxAttempts` (default `4`: 1 initial attempt + 3 retries). Permanent failures (SMTP 5xx recipient/syntax rejection, invalid configuration, exhausted attempts) transition to `failed`.
- **FR-EMAIL-006 — Manual retry, cancel, and idempotency:** Fleet Administrators can inspect delivery logs, manually trigger a retry on `failed` messages, and cancel `queued` or `retrying` messages before final dispatch. Callers may supply an optional `IdempotencyKey` so duplicate retries from upstream workflows do not send duplicate emails.
- **FR-EMAIL-007 — Non-blocking caller isolation:** Consistent with [notifications-module-plan.md](notifications-module-plan.md) §6 and [orders-module-plan.md](orders-module-plan.md) §2, an email delivery problem must never fail or roll back the caller's business transaction (order, quotation, trip, payment, or registration).

### 2.2 Non-functional and security requirements

- **NFR-EMAIL-001 — Zero secret or token leakage (`apps/api/CLAUDE.md`):** SMTP credentials never appear in `appsettings.json`, git, logs, or API responses. Auth emails carrying verification, password-reset, or activation tokens set `RedactBodyInLog = true`: `EmailLog` persists recipient/subject/status metadata only, stores `NULL` for `TextBody`/`HtmlBody`/`TemplateData`, and sets `IsBodyRedacted = true`. Application logs (`ILogger`) never print message bodies, tokens, NICs, or `Bcc` lists.
- **NFR-EMAIL-002 — Development pickup mode:** When `Email:Transport` is `"pickup"` (default in `Development` and tests), messages are written as `.eml` / `.txt` files under `Email:PickupDirectory` (`App_Data/dev-emails/`, git-ignored) while still recording `EmailLog` rows (`status = "sent"`), preserving existing QA flows in [auth-api-testing.md](../testing/auth-api-testing.md) without requiring external SMTP.
- **NFR-EMAIL-003 — Access control:** Internal modules call `IEmailService` in-process. REST endpoints under `/api/emails` follow deny-by-default authorization: Fleet Administrators (`RequireFleetAdministrator`) can list, view, send, retry, and cancel; Fleet Owners (read-only everywhere per `apps/api/CLAUDE.md`) may read logs if granted `RequireAuditTrailReader`, or are denied until confirmed (§12). All other roles receive `403 Forbidden`.
- **NFR-EMAIL-004 — Performance & bounding:** Attachment bytes for queued retries are stored cleanly (attachment spool / `EmailAttachments`) so list queries on `EmailLogs` never scan binary payloads. Dispatch uses a bounded `Channel<Guid>` wake-up queue plus periodic database polling for due retries (`NextRetryAt <= now`).

---

## 3. Module layout and dependencies (KAN-355)

Follows [ADR-0002](../adr/0002-modular-monolith-modules.md) and the structure of `Auth`, `Orders`, `Trips`, and `Notifications`:

```text
apps/api/src/Modules/Email/
├── FleetSync.Modules.Email.Contracts/          # Zero external dependencies
│   ├── EmailContracts.cs                       # EmailRecipient, EmailAttachmentInput, EmailSendResult, EmailStatus
│   └── IEmailService.cs                        # Public contract consumed by Auth, Orders, Notifications, etc.
└── FleetSync.Modules.Email/
    ├── Domain/                                 # EmailLog, EmailAttachment, EmailEnums, retry/state rules
    ├── Application/
    │   ├── Common/                             # EmailError, EmailErrors, Result<T>, validation rules
    │   ├── Sending/                            # EmailService (enqueue + idempotency + template rendering)
    │   └── Logs/                               # List, details, manual retry, cancel queries/commands
    ├── Infrastructure/
    │   ├── Persistence/                        # EmailDbContext (schema "email"), configurations, migrations, design-time factory
    │   ├── Templates/                          # Built-in template registry / renderer
    │   ├── Storage/                            # Attachment spool for queued retries (local path or Documents contract later)
    │   └── Transport/                          # IEmailTransport, MailKitSmtpTransport, PickupFolderEmailTransport, EmailDispatchService (BackgroundService)
    ├── Endpoints/                              # Minimal API routes under /api/emails
    ├── EmailModule.cs                          # Only public types: AddEmailModule() / MapEmailEndpoints()
    └── EmailOptions.cs                         # Strongly-typed configuration bound from "Email"
tests/
├── FleetSync.Modules.Email.UnitTests/          # Domain transitions, retry backoff, validation, redaction, pickup transport
└── FleetSync.IntegrationTests/Email/           # PostgreSQL migrations, EmailLog persistence, concurrency, RBAC endpoints
```

- **Schema:** **`email`** (not in Supabase's reserved list `auth`, `storage`, `realtime`, `extensions`, `graphql`, `vault`, `cron`; [ADR-0003](../adr/0003-database-environments.md)).
- **Migration history table:** `email."__EFMigrationsHistory"`.
- **Error codes:** `email.*` (plus shared `validation_failed`).
- **SMTP library (proposed):** `MailKit` added to `FleetSync.Modules.Email.csproj` (none of the existing `.csproj` files have an SMTP package yet; Microsoft recommends `MailKit` over the deprecated `System.Net.Mail.SmtpClient`).
- **Project dependency graph (acyclic):**
  - `FleetSync.Modules.Email.Contracts` → no dependencies.
  - `FleetSync.Modules.Email` → `Email.Contracts`, `FleetSync.Application` (shared policies/roles).
  - `Notifications`, `Auth`, `Orders`, `Trips`, `Payments`, `Maintenance` → reference `Email.Contracts` only (never `Email` internals or tables).

---

## 4. SMTP and module configuration (KAN-355)

Bound to `EmailOptions` from the `"Email"` configuration section (`EmailOptions.SectionName = "Email"`), matching `AuthOptions`, `OrdersOptions`, `TripsOptions`, and `PushOptions`.

### 4.1 Configuration keys

| Key | Type | Default | Secret? | Notes |
|---|---|---|---|---|
| `Email:Transport` | string | `"Pickup"` (every environment) | No | `"Pickup"` writes `.eml` files locally; `"Smtp"` connects via MailKit once `Email:Smtp:*` is set (case-insensitive) |
| `Email:WorkerEnabled` | bool | `true` | No | Runs the background dispatch worker. The integration tests turn it off and run it themselves |
| `Email:PickupDirectory` | string | `"App_Data/dev-emails"` | No | Relative to API content root; shared with Auth/Orders dev emails |
| `Email:AttachmentSpoolPath` | string | `"App_Data/email-spool"` | No | Temporary encrypted/private disk spool for queued attachment bytes until `sent` / purged |
| `Email:FromAddress` | string | `"noreply@fleetsync.local"` | No | Default sender email (`MAIL FROM` / `From` header) |
| `Email:FromName` | string | `"FleetSync"` | No | Default display name for `From` |
| `Email:ReplyToAddress` | string? | `null` | No | Optional default `Reply-To` address |
| `Email:Smtp:Host` | string | `""` | No | SMTP server hostname (required at startup when `Transport = "smtp"`) |
| `Email:Smtp:Port` | int | `587` | No | `587` (STARTTLS), `465` (SSL-on-connect), or `1025` (local Mailpit) |
| `Email:Smtp:SecurityMode` | string | `"starttls"` | No | `"starttls"`, `"ssl-on-connect"`, or `"none"` (maps to MailKit `SecureSocketOptions`) |
| `Email:Smtp:Username` | string? | `null` | **Yes** | SMTP auth username; omit only if relay allows IP-authenticated unauthenticated mail |
| `Email:Smtp:Password` | string? | `null` | **Yes** | SMTP auth password / API key (e.g. SendGrid / Brevo / SES SMTP password) |
| `Email:Smtp:TimeoutSeconds` | int | `30` | No | Per-attempt network/SMTP timeout (`1..120`) |
| `Email:Retry:MaxAttempts` | int | `4` | No | Total attempts (1 initial + 3 retries) before moving to terminal `failed` |
| `Email:Retry:BaseDelaySeconds` | int | `30` | No | Exponential backoff base: `BaseDelay * 4^(attempt - 1)` + jitter (30 s, 2 min, 8 min) |
| `Email:Retry:PollIntervalSeconds` | int | `15` | No | Background timer poll interval for due `retrying` / `queued` rows |
| `Email:Retry:BatchSize` | int | `20` | No | Max rows claimed per poll cycle |
| `Email:Limits:MaxRecipientsPerMessage` | int | `50` | No | Combined `To + Cc + Bcc` ceiling |
| `Email:Limits:MaxAttachmentsPerMessage` | int | `5` | No | Matches `Auth:Documents:MaxFileCount` |
| `Email:Limits:MaxAttachmentSizeBytes` | long | `5242880` | No | 5 MiB per file (matches `Auth:Documents:MaxFileSizeBytes`) |
| `Email:Limits:MaxTotalAttachmentSizeBytes` | long | `10485760` | No | 10 MiB combined attachments per email |

Startup validation (`ValidateOnStart()`): when `Email:Transport == "smtp"`, the API refuses to start if `Email:Smtp:Host` or `Email:FromAddress` is blank or `Email:Smtp:Port` is outside `1..65535`.
For that reason `appsettings.json` ships with `"Pickup"`: an environment without SMTP settings (including Production on
the VM) still starts and saves emails as files. Switch a server to real delivery by setting `Email__Transport=smtp`
together with the `Email__Smtp__*` values.

### 4.2 Environment configuration

`apps/api/src/FleetSync.Api/appsettings.json` (non-secret defaults):

```json
{
  "Email": {
    "Transport": "Pickup",
    "PickupDirectory": "App_Data/dev-emails",
    "AttachmentSpoolPath": "App_Data/email-spool",
    "FromAddress": "noreply@fleetsync.lk",
    "FromName": "FleetSync",
    "Smtp": {
      "Port": 587,
      "SecurityMode": "starttls",
      "TimeoutSeconds": 30
    },
    "Retry": {
      "MaxAttempts": 4,
      "BaseDelaySeconds": 30,
      "PollIntervalSeconds": 15,
      "BatchSize": 20
    },
    "Limits": {
      "MaxRecipientsPerMessage": 50,
      "MaxAttachmentsPerMessage": 5,
      "MaxAttachmentSizeBytes": 5242880,
      "MaxTotalAttachmentSizeBytes": 10485760
    }
  }
}
```

`apps/api/src/FleetSync.Api/appsettings.Development.json`:

```json
{
  "Email": {
    "Transport": "Pickup"
  }
}
```

On the VM, `compose.yaml` keeps the pickup folder and spool on the API's data volume
(`Email__PickupDirectory=/app/data/emails`, `Email__AttachmentSpoolPath=/app/data/email-spool`).

Local secrets (ASP.NET Core User Secrets, never committed):

```powershell
dotnet user-secrets set "Email:Smtp:Host" "smtp.example.com" --project apps/api/src/FleetSync.Api
dotnet user-secrets set "Email:Smtp:Username" "<smtp-user>" --project apps/api/src/FleetSync.Api
dotnet user-secrets set "Email:Smtp:Password" "<smtp-password>" --project apps/api/src/FleetSync.Api
```

Production / VM `.env` keys for real delivery (matching [azure-vm-hosting.md](../runbooks/azure-vm-hosting.md), where they are
commented out until an SMTP provider is chosen, §12 #4):

```text
Email__Transport=smtp
Email__FromAddress=noreply@fleetsync.lk
Email__Smtp__Host=<smtp-host>
Email__Smtp__Port=587
Email__Smtp__SecurityMode=starttls
Email__Smtp__Username=<smtp-user>
Email__Smtp__Password=<smtp-password>
```

> **Optional local SMTP testing:** `compose.yaml` currently only defines the `postgres` (`postgres:18`) service. To test real MIME/SMTP delivery locally without external mail, an optional `mailpit` service (`axllent/mailpit`, SMTP `1025`, Web UI `8025`) can be added later under a Docker Compose profile without touching default `docker compose up -d`.

---

## 5. PostgreSQL schema — `EmailLog` and `EmailAttachments` (KAN-355)

Follows FleetSync EF Core conventions: GUID v7 primary keys created in Domain (`ValueGenerated.Never`), PascalCase table and column names in schema `email`, enums stored as strings (DI-14), UTC `timestamptz` (`DateTimeOffset`), and PostgreSQL `xmin` concurrency token (`Version`) to prevent duplicate dispatch across workers or concurrent manual retries.

### 5.1 Entity summary

#### `email."EmailLogs"`

| Column | PostgreSQL type | Nullable | Notes |
|---|---|---|---|
| `Id` | `uuid` | No | PK (`Guid.CreateVersion7()`) |
| `FromAddress` | `character varying(320)` | No | Sender address used |
| `FromName` | `character varying(150)` | Yes | Sender display name |
| `ReplyToAddress` | `character varying(320)` | Yes | Optional reply-to address |
| `ToAddresses` | `jsonb` | No | JSON array of `{ "email": "...", "name": "..." }` (min 1) |
| `CcAddresses` | `jsonb` | No | JSON array of `{ "email": "...", "name": "..." }` (default `'[]'`) |
| `BccAddresses` | `jsonb` | No | JSON array of `{ "email": "...", "name": "..." }` (default `'[]'`) |
| `Subject` | `character varying(300)` | No | Rendered email subject |
| `TextBody` | `text` | Yes | Plain-text body (`NULL` when `IsBodyRedacted = true`) |
| `HtmlBody` | `text` | Yes | HTML body (`NULL` when `IsBodyRedacted = true`) |
| `TemplateKey` | `character varying(100)` | Yes | e.g. `auth.verify-email`, `orders.fare-quotation` |
| `TemplateData` | `jsonb` | Yes | Sanitized template parameters (`NULL` when `IsBodyRedacted = true`) |
| `IsBodyRedacted` | `boolean` | No | `true` for Auth token emails (verify, reset, activation); prevents storing tokens at rest in logs |
| `SourceModule` | `character varying(50)` | No | Calling module (`Auth`, `Orders`, `Trips`, `Payments`, `Maintenance`, `Notifications`, `Email`) |
| `CorrelationType` | `character varying(50)` | Yes | e.g. `Order`, `Trip`, `UserApplication`, `Payment`, `ServiceSchedule` |
| `CorrelationId` | `character varying(100)` | Yes | Business reference or GUID (`ORD-1053`, `TRP-2208`, …) |
| `RequestedByUserId` | `uuid` | Yes | Plain `Guid` (no cross-schema FK to `identity."Users"`, ADR-0002) |
| `IdempotencyKey` | `character varying(120)` | Yes | Unique filtered index (`WHERE "IdempotencyKey" IS NOT NULL`) |
| `Status` | `character varying(20)` | No | `queued`, `sending`, `retrying`, `sent`, `failed`, `cancelled` |
| `AttemptCount` | `integer` | No | Number of dispatch attempts performed (`>= 0`) |
| `MaxAttempts` | `integer` | No | Retry ceiling copied from `Email:Retry:MaxAttempts` at enqueue time (`>= 1`) |
| `NextRetryAt` | `timestamp with time zone` | Yes | Set for `queued` (immediate = `CreatedAt`) and `retrying`; `NULL` when terminal or `sending` |
| `LastAttemptAt` | `timestamp with time zone` | Yes | Timestamp of most recent dispatch attempt |
| `SentAt` | `timestamp with time zone` | Yes | Timestamp accepted by SMTP / written to pickup directory |
| `ProviderMessageId` | `character varying(255)` | Yes | RFC 5322 `Message-Id` returned/generated on send |
| `LastErrorCode` | `character varying(80)` | Yes | Sanitized error code (`smtp.timeout`, `smtp.auth_failed`, `smtp.recipient_rejected`, …) |
| `LastErrorMessage` | `character varying(1000)` | Yes | Sanitized diagnostic message (credentials/tokens stripped) |
| `CreatedAt` | `timestamp with time zone` | No | UTC enqueue timestamp |
| `UpdatedAt` | `timestamp with time zone` | No | UTC last state transition timestamp |
| `xmin` | `xid` (system column) | No | EF Core `Version` row-version concurrency token |

#### `email."EmailAttachments"`

| Column | PostgreSQL type | Nullable | Notes |
|---|---|---|---|
| `Id` | `uuid` | No | PK (`Guid.CreateVersion7()`) |
| `EmailLogId` | `uuid` | No | FK → `email."EmailLogs"("Id")` (`ON DELETE CASCADE`) |
| `SortOrder` | `integer` | No | 0-based attachment order (`unique(EmailLogId, SortOrder)`) |
| `FileName` | `character varying(255)` | No | Sanitized filename (`quotation-QT-2026-0001.pdf`) |
| `ContentType` | `character varying(120)` | No | MIME type (`application/pdf`, `image/png`, …) |
| `SizeBytes` | `bigint` | No | Check `> 0` |
| `Sha256Checksum` | `character(64)` | No | Lowercase hex SHA-256 of payload |
| `DocumentId` | `uuid` | Yes | Optional reference to Documents module (M10); plain `Guid` |
| `StorageKey` | `character varying(500)` | Yes | Spool path/key holding payload while `queued`/`retrying`; deleted once `sent` or purged |
| `CreatedAt` | `timestamp with time zone` | No | UTC timestamp |

### 5.2 PostgreSQL DDL (reference)

```sql
CREATE SCHEMA IF NOT EXISTS email;

CREATE TABLE email."EmailLogs" (
    "Id"                uuid                     PRIMARY KEY,
    "FromAddress"       character varying(320)   NOT NULL,
    "FromName"          character varying(150)   NULL,
    "ReplyToAddress"    character varying(320)   NULL,
    "ToAddresses"       jsonb                    NOT NULL,
    "CcAddresses"       jsonb                    NOT NULL DEFAULT '[]'::jsonb,
    "BccAddresses"      jsonb                    NOT NULL DEFAULT '[]'::jsonb,
    "Subject"           character varying(300)   NOT NULL,
    "TextBody"          text                     NULL,
    "HtmlBody"          text                     NULL,
    "TemplateKey"       character varying(100)   NULL,
    "TemplateData"      jsonb                    NULL,
    "IsBodyRedacted"    boolean                  NOT NULL DEFAULT false,
    "SourceModule"      character varying(50)    NOT NULL,
    "CorrelationType"   character varying(50)    NULL,
    "CorrelationId"     character varying(100)   NULL,
    "RequestedByUserId" uuid                     NULL,
    "IdempotencyKey"    character varying(120)   NULL,
    "Status"            character varying(20)    NOT NULL,
    "AttemptCount"      integer                  NOT NULL DEFAULT 0,
    "MaxAttempts"       integer                  NOT NULL DEFAULT 4,
    "NextRetryAt"       timestamp with time zone NULL,
    "LastAttemptAt"     timestamp with time zone NULL,
    "SentAt"            timestamp with time zone NULL,
    "ProviderMessageId" character varying(255)   NULL,
    "LastErrorCode"     character varying(80)    NULL,
    "LastErrorMessage"  character varying(1000)  NULL,
    "CreatedAt"         timestamp with time zone NOT NULL,
    "UpdatedAt"         timestamp with time zone NOT NULL,
    CONSTRAINT "CK_EmailLogs_Status"
        CHECK ("Status" IN ('queued', 'sending', 'retrying', 'sent', 'failed', 'cancelled')),
    CONSTRAINT "CK_EmailLogs_Attempts"
        CHECK ("AttemptCount" >= 0 AND "MaxAttempts" >= 1)
);

CREATE TABLE email."EmailAttachments" (
    "Id"             uuid                   PRIMARY KEY,
    "EmailLogId"     uuid                   NOT NULL REFERENCES email."EmailLogs"("Id") ON DELETE CASCADE,
    "SortOrder"      integer                NOT NULL,
    "FileName"       character varying(255) NOT NULL,
    "ContentType"    character varying(120) NOT NULL,
    "SizeBytes"      bigint                 NOT NULL,
    "Sha256Checksum" character(64)          NOT NULL,
    "DocumentId"     uuid                   NULL,
    "StorageKey"     character varying(500) NULL,
    "CreatedAt"      timestamp with time zone NOT NULL,
    CONSTRAINT "CK_EmailAttachments_SizeBytes" CHECK ("SizeBytes" > 0)
);

-- Dispatcher poll: find due queued/retrying rows quickly
CREATE INDEX "IX_EmailLogs_DispatchDue"
    ON email."EmailLogs" ("NextRetryAt", "CreatedAt")
    WHERE "Status" IN ('queued', 'retrying');

-- Admin log list: newest first, filterable by status or module
CREATE INDEX "IX_EmailLogs_Status_CreatedAt"
    ON email."EmailLogs" ("Status", "CreatedAt" DESC, "Id" DESC);

CREATE INDEX "IX_EmailLogs_SourceModule_CreatedAt"
    ON email."EmailLogs" ("SourceModule", "CreatedAt" DESC);

-- Business correlation lookup (e.g. emails sent for ORD-1053)
CREATE INDEX "IX_EmailLogs_Correlation"
    ON email."EmailLogs" ("CorrelationType", "CorrelationId")
    WHERE "CorrelationType" IS NOT NULL;

-- Idempotency guard
CREATE UNIQUE INDEX "IX_EmailLogs_IdempotencyKey"
    ON email."EmailLogs" ("IdempotencyKey")
    WHERE "IdempotencyKey" IS NOT NULL;

-- Attachment ordering per email
CREATE UNIQUE INDEX "IX_EmailAttachments_EmailLogId_SortOrder"
    ON email."EmailAttachments" ("EmailLogId", "SortOrder");
```

---

## 6. Delivery pipeline and retry lifecycle (KAN-355)

Mirrors `PushQueue` + `PushDeliveryService` in `Notifications`, upgraded to a **database-backed outbox** so queued emails survive API restarts:

1. **Enqueue (`IEmailService.SendAsync`):**
   - Validates recipients (`To`, `Cc`, `Bcc`), limits, template/body, and attachments.
   - If `IdempotencyKey` already exists in `email."EmailLogs"`, returns the existing `(EmailLog.Id, Status)` without creating a duplicate.
   - Writes attachment bytes (if any) to `Email:AttachmentSpoolPath` and inserts `EmailLog` (`Status = queued`, `NextRetryAt = now`) + `EmailAttachments` in `EmailDbContext`.
   - If `RedactBodyInLog` is `true`, hands the rendered transient payload to the in-memory wake-up channel while storing `NULL` in `TextBody`/`HtmlBody`/`TemplateData` on the `EmailLog` row. *(Note: if the process restarts before a redacted auth email finishes sending, the user simply triggers "Resend verification" / "Forgot password" rather than persisting sensitive single-use tokens in the database.)*
   - Pushes `EmailLog.Id` onto a bounded `Channel<Guid>` (non-blocking) so `EmailDispatchService` processes it immediately.
2. **Dispatch (`EmailDispatchService : BackgroundService`):**
   - Wakes on either `Channel` signal or `PeriodicTimer` (`Email:Retry:PollIntervalSeconds`, default `15s`) so crashed/restarted `queued` and due `retrying` rows are picked up automatically.
   - Claims a row atomically using `Status = sending` guarded by PostgreSQL `xmin` concurrency (`Version`). Also recovers stale `sending` rows whose `LastAttemptAt` exceeds `TimeoutSeconds * 2` (crash recovery).
   - Builds the `MimeMessage` (setting `To`, `Cc`, `Bcc`, `Reply-To`, `TextBody`, `HtmlBody`, and `Attachments` from spool/Documents) and sends via `IEmailTransport` (`MailKitSmtpTransport` or `PickupFolderEmailTransport`).
3. **Outcome handling:**
   - **Success:** `Status = sent`, `SentAt = now`, `ProviderMessageId` saved, `NextRetryAt = null`, spool files cleaned up.
   - **Transient failure** (network error, timeout, SMTP 421/450/451/452): increments `AttemptCount`. If `AttemptCount < MaxAttempts`, sets `Status = retrying` and `NextRetryAt = now + BaseDelaySeconds * 4^(AttemptCount - 1) + jitter`; otherwise sets `Status = failed` (`NextRetryAt = null`).
   - **Permanent failure** (SMTP 5xx syntax/mailbox unavailable, bad MIME/attachment): increments `AttemptCount`, sets `Status = failed`, `NextRetryAt = null` immediately without burning retry cycles.

```text
  [queued] ──(claim)──▶ [sending] ──(SMTP 2xx / pickup)──▶ [sent]
     ▲                      │
     │             (transient error & AttemptCount < MaxAttempts)
     │                      ▼
     │                  [retrying] ──(NextRetryAt <= now)──▶ [sending]
     │                      │
     │             (permanent 5xx OR AttemptCount >= MaxAttempts)
     │                      ▼
     └──(admin retry)── [failed]

  [queued | retrying] ──(admin cancel)──▶ [cancelled]
```

---

## 7. Public C# contract — `IEmailService` (KAN-355)

Published in `FleetSync.Modules.Email.Contracts` (no dependencies), following the style of `INotificationSender` and `IStaffDirectory`:

```csharp
namespace FleetSync.Modules.Email.Contracts;

/// <summary>
/// Public contract of the Email Management module (ADR-0002, KAN-355).
/// Enqueues transactional emails into PostgreSQL (email."EmailLogs") for asynchronous SMTP
/// delivery with retries. Validation failures throw/return validation errors; SMTP delivery
/// failures are recorded on the log and retried asynchronously without failing the caller.
/// </summary>
public interface IEmailService
{
    Task<EmailSendResult> SendAsync(EmailMessageRequest request, CancellationToken cancellationToken = default);

    Task<EmailStatusSnapshot?> GetStatusAsync(Guid emailLogId, CancellationToken cancellationToken = default);

    Task<bool> RetryAsync(Guid emailLogId, CancellationToken cancellationToken = default);
}

public sealed record EmailRecipient(string Email, string? DisplayName = null);

public sealed record EmailAttachmentInput(
    string FileName,
    string ContentType,
    ReadOnlyMemory<byte> Content = default,
    Guid? DocumentId = null);

public sealed record EmailMessageRequest(
    IReadOnlyList<EmailRecipient> To,
    string? Subject = null,
    string? TextBody = null,
    string? HtmlBody = null,
    IReadOnlyList<EmailRecipient>? Cc = null,
    IReadOnlyList<EmailRecipient>? Bcc = null,
    IReadOnlyList<EmailAttachmentInput>? Attachments = null,
    string? TemplateKey = null,
    IReadOnlyDictionary<string, string>? TemplateVariables = null,
    string? ReplyTo = null,
    string SourceModule = "Email",
    string? CorrelationType = null,
    string? CorrelationId = null,
    Guid? RequestedByUserId = null,
    string? IdempotencyKey = null,
    bool RedactBodyInLog = false);

public sealed record EmailSendResult(Guid EmailLogId, EmailDeliveryStatus Status, bool Deduplicated = false);

public sealed record EmailStatusSnapshot(
    Guid EmailLogId,
    EmailDeliveryStatus Status,
    int AttemptCount,
    int MaxAttempts,
    DateTimeOffset? NextRetryAt,
    DateTimeOffset? SentAt,
    string? LastErrorCode,
    string? LastErrorMessage);

// Serialized as kebab-case strings by the host's JSON options ("queued", "sending", ...).
public enum EmailDeliveryStatus
{
    Queued,
    Sending,
    Retrying,
    Sent,
    Failed,
    Cancelled,
}
```

---

## 8. REST endpoints (KAN-355)

All routes live under `/api/emails`, OpenAPI tag `Email`, deny-by-default authorization (the shared `FleetSyncPolicies.RequireFleetAdministrator`, which Auth's account management uses too; read-only `GET` access for `FleetOwner` under `RequireAuditTrailReader` is open in §12). Lists use standard pagination (`page` default `1`, `pageSize` default `20`, max `100`).

| Method | Route | Who | Request | Response |
|---|---|---|---|---|
| `GET` | `/api/emails?status=&sourceModule=&recipient=&correlationType=&correlationId=&from=&to=&page=&pageSize=` | Fleet Administrator | Query filters | `200 EmailLogPage` (newest first, with `statusCounts`) |
| `GET` | `/api/emails/{id:guid}` | Fleet Administrator | — | `200 EmailLogDetailResponse` (`404 email.not_found`) |
| `POST` | `/api/emails` | Fleet Administrator | `SendEmailHttpRequest` (JSON with base64 `attachments`, or `multipart/form-data` with a `metadata` JSON field, or plain `to`/`subject`/`textBody`/… fields, plus files) | `202 EmailSendResult` (`Location: /api/emails/{id}`; `deduplicated: true` for a repeated `idempotencyKey`; `415` for other content types) |
| `POST` | `/api/emails/{id:guid}/retry` | Fleet Administrator | — | `202 EmailLogDetailResponse` (`404`, or `409 email.cannot_retry`) |
| `POST` | `/api/emails/{id:guid}/cancel` | Fleet Administrator | — | `204` (`404`, or `409 email.cannot_cancel`) |
| `POST` | `/api/emails/test` | Fleet Administrator | `{ to, subject?, body? }` | `202 EmailSendResult` (diagnostic SMTP / pickup verification) |

### Response shapes

- **`EmailLogSummaryResponse`:** `{ id, sourceModule, correlationType?, correlationId?, subject, to, ccCount, bccCount, attachmentCount, status, attemptCount, maxAttempts, nextRetryAt?, sentAt?, lastErrorCode?, createdAt }`.
- **`EmailLogPage`:** `{ items, page, pageSize, totalCount, statusCounts }` where `statusCounts` holds totals for `queued`, `sending`, `retrying`, `sent`, `failed`, `cancelled`.
- **`EmailLogDetailResponse`:** `{ id, fromAddress, fromName?, replyToAddress?, to, cc, bcc, subject, textBody?, htmlBody?, templateKey?, isBodyRedacted, sourceModule, correlationType?, correlationId?, requestedByUserId?, status, attemptCount, maxAttempts, nextRetryAt?, lastAttemptAt?, sentAt?, providerMessageId?, lastErrorCode?, lastErrorMessage?, attachments, createdAt, updatedAt }`.
  - When `isBodyRedacted == true`, `textBody` and `htmlBody` are returned as `null`.
  - Each item in `attachments` is `{ id, fileName, contentType, sizeBytes, sha256Checksum, documentId? }`.

---

## 9. Errors

RFC 9457 `ProblemDetails` with `errorCode` and `traceId`, matching `Auth`, `Orders`, `Trips`, and `Notifications`:

| `errorCode` | Status | When |
|---|---|---|
| `validation_failed` | 400 | Empty/invalid `to`/`cc`/`bcc`, recipient count > limit, missing subject/body/template, unknown `templateKey`, invalid or oversized attachment |
| `email.not_found` | 404 | Unknown `EmailLog` id |
| `email.cannot_retry` | 409 | Retrying an email whose status is not `failed` (or `cancelled`) |
| `email.cannot_cancel` | 409 | Cancelling an email that is already `sent`, `failed`, or `cancelled` |
| `email.transport_disabled` | 503 | Optional health/diagnostic endpoint check when SMTP configuration is invalid |

---

## 10. Cross-module dependencies and migration path

Resolves the open email questions tracked in [notifications-module-plan.md](notifications-module-plan.md) §10 and [orders-module-plan.md](orders-module-plan.md) §10:

| Caller | Integration plan |
|---|---|
| `Notifications` (`InAppNotificationSender`) | References `Email.Contracts` (`IEmailService`) and `Auth.Contracts` (`IStaffDirectory.FindUsersAsync`) to resolve `RecipientUserIds` → email addresses and forward `NotificationChannels.Email` requests |
| `Auth` (`IEmailSender`) | Replaces `PickupFolderEmailSender` with an adapter calling `IEmailService` with `SourceModule = "Auth"`, `RedactBodyInLog = true`; Auth's `App_Data/dev-emails/` behavior remains identical when `Email:Transport = "pickup"` |
| `Orders` (`IOrderEmailSender`) | Replaces `PickupFolderOrderEmailSender` with an adapter calling `IEmailService` with `SourceModule = "Orders"`, `CorrelationType = "Order"`, `CorrelationId = order.OrderNumber` |
| `Trips` (`TripNotifier`), `Payments`, `Maintenance` | Continue using `INotificationSender` (`NotificationChannels.Email`) for simple user notifications, or call `IEmailService` directly when `Cc`, `Bcc`, or file attachments (such as invoice PDFs) are required |
| `Documents` (M10, Arawindi) | Once Documents exposes a contract, `EmailAttachmentInput.DocumentId` can resolve stored documents directly instead of requiring callers to pass raw bytes |

---

## 11. Tests

Both suites run in CI (`.github/workflows/ci.yml`).

- **Unit (`tests/FleetSync.Modules.Email.UnitTests`, KAN-357):**
  - Options: defaults, the validator (an `smtp` transport without a host, unknown transports, bad ports and security
    modes, a blank spool path, limits) and the shipped `appsettings.json`, which must start in every environment.
  - `EmailLog` state machine: `queued` → `sending` → `sent` / `retrying` / `failed`, `MaxAttempts` exhaustion, stale
    `sending` recovery, manual retry from `failed`/`cancelled`, cancel from `queued`/`retrying`, redaction, attachments.
  - Request rules (recipients, deduplication and caps, subject/body/template, attachment count, size, total size,
    blocked extensions and MIME types), template rendering, retry backoff and jitter bounds.
  - Attachment spool (save, read, delete, path-traversal guard), MIME building (sender defaults and overrides,
    header-injection and bad-address refusal, attachments from bytes or the spool) and the Pickup transport's `.eml`
    output without the `Bcc` header.
- **Integration (`tests/FleetSync.IntegrationTests/Email/EmailApiTests.cs`, real PostgreSQL):**
  - Access: `401` signed out; `403` for `coordinator`, `customer`, `owner` and `driver` on every route; a real Fleet
    Administrator account is allowed. `Auth/FleetAdministratorPolicyTests` pins the shared policy's role list.
  - Sending: JSON, multipart with `metadata`, multipart with plain fields; `400 validation_failed` for missing
    recipients, bad metadata JSON, too many / oversized / empty / executable attachments and bad base64; `415` for other
    content types.
  - Idempotency: a repeated key returns the first email (`deduplicated: true`); five concurrent sends with one key
    queue a single row (unique index).
  - Log: newest first, status counts unaffected by the status filter, filters, paging, recipient search, invalid
    queries, `404 email.not_found`, redacted bodies returned as `null`.
  - Retry/cancel `409` rules for queued, cancelled, failed and sent emails.
  - Delivery: the worker sends through Pickup (`.eml` with the attachment), skips cancelled emails, delivers a redacted
    body while the log keeps it hidden; `POST /api/emails/test` is queued and delivered. The test host sets
    `Email:WorkerEnabled=false` and runs `ProcessDueBatchAsync` itself, with the pickup folder and spool in a temp folder.

---

## 12. Decisions needed

| # | Question | Who | Default if no answer |
|---|---|---|---|
| 1 | Should `Notifications` accept optional `EmailContent` (template/attachments) on `NotificationRequest`, or only forward title/body while rich emails call `IEmailService` directly? (`notifications-module-plan.md` §10 #1–#2) | Arawindi, Welihena | Forward title/body via `INotificationSender` for simple alerts; call `IEmailService` directly for templates, `Cc`/`Bcc`, and attachments |
| 2 | Should `FleetOwner` (read-only across the system per `apps/api/CLAUDE.md`) have `GET /api/emails` access under `RequireAuditTrailReader`, or keep `/api/emails` strictly `RequireFleetAdministrator`? | Arawindi, Prasad | `RequireFleetAdministrator` only |
| 3 | Retention window for `EmailLogs` metadata and temporary attachment spool cleanup | Arawindi, Team | Delete spool bytes immediately upon `sent` (and after 7 days for `failed`/`cancelled`); keep `EmailLogs` rows 90 days |
| 4 | SMTP provider for staging / production (Azure Communication Services Email, SendGrid, Brevo, or Google Workspace relay) | Arawindi, Senuth | Any standard SMTP relay configured via `Email:Smtp:*` secrets; `MailKit` is provider-agnostic |
| 5 | Confirm moving `Auth` (`IEmailSender`) and `Orders` (`IOrderEmailSender`) onto `IEmailService` in a follow-up PR (`orders-module-plan.md` §10 #6, `notifications-module-plan.md` §10 #3) | Arawindi, Prasad, Thamod | Keep thin module interfaces in `Auth`/`Orders` backed by `IEmailService` |
