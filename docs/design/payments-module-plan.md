# Payments module — design plan

KAN-266 (requirements and flow), KAN-267 (architecture and security), KAN-393 (payment API contracts). Owner:
Dissanayake. Status: **proposed, for team review** (23 Dec 2026). Nothing here is built yet.

Sources: DI-22 (payments in scope, decided 10 Nov 2026), DI-06 (automatic full refund on cancellation), use cases
*Make Payment* and *Download Invoice* (`use-cases.md`), the EER (`data-model.md`: PAYMENT, REFUND, INVOICE), the Orders
domain (`TransportOrder.RecordPayment`, `OrderPaymentStatus`, `OrderEvent`), and the web pages in
`apps/web/src/features/payments` (Payment, Payment result, Payment history, Invoice preview). PayHere facts come from
PayHere's official documentation, linked where used (pages last checked 23 Dec 2026).

Rules this plan keeps: card payments only, through **PayHere**; FleetSync never sees or stores a card number (the web
already has no card fields: `CardPaymentCard.tsx`); money is `decimal(18,2)` LKR (DI-27); times are UTC
(`timestamptz`); enums are stored as strings (DI-14) and sent as kebab-case JSON; GUID v7 keys (DI-05); ADR-0002 module
boundaries.

## 1. Module layout

```
Modules/Payments/
├── FleetSync.Modules.Payments.Contracts/   public: events other modules handle (PaymentSucceeded…), later IPaymentsForX
└── FleetSync.Modules.Payments/
    ├── Domain/                 Payment, PaymentNotification, PaymentStatus, Invoice (later Refund)
    ├── Application/
    │   ├── Checkout/           start checkout, PayHere payload and hash
    │   ├── Notify/             verify md5sig, apply the result, idempotency
    │   ├── CustomerPayments/   status (result page), history and KPIs
    │   └── Abstractions/       IPaymentNumbers, IPayHereSigner
    ├── Infrastructure/
    │   ├── Persistence/        PaymentsDbContext (schema "payments", own migrations history)
    │   └── PayHere/            PayHereOptions, signer (MD5), later the refund client
    ├── Endpoints/              CustomerPaymentEndpoints, PayHereNotifyEndpoints
    └── PaymentsModule.cs       AddPaymentsModule() / MapPaymentsEndpoints()
```

- **Schema** `payments` (not reserved by Supabase). Routes under `/api/customer/payments` (customer) and
  `/api/payments/payhere/notify` (PayHere, no login). Start checkout sits under the order:
  `POST /api/customer/orders/{orderNumber}/payments` (the brief's route; mapped by Payments, not Orders).
- **References**: Payments → `Orders.Contracts` (new `IOrdersForPayments`, §6) and `Auth.Contracts`
  (`ICustomerDirectory`, for the caller's company and billing contact). Nothing references Payments except through
  `Payments.Contracts`.
- **Orders keeps its `PaymentStatus`** as a projection (as `OrderEnums.cs` already says: "the Payments module owns the
  payments themselves and updates this value"). Coordinator screens, Trips (`ready-orders` = accepted and paid) and the
  customer order pages keep reading it from Orders.

## 2. Flow

1. **Pay now.** The customer opens Pay (`/customer/quotations/{orderNumber}/pay`). The page shows the summary from the
   existing `GET /api/customer/orders/{orderNumber}/quotation` (total, validity, route); no new summary endpoint.
2. **Start checkout.** The page calls `POST /api/customer/orders/{orderNumber}/payments`. Payments asks Orders whether
   the order is payable and for how much (`IOrdersForPayments.GetPayableAsync`), creates a **pending** payment attempt
   with its own number (`PAY-2026-000123`), signs the PayHere payload on the server and returns it.
3. **PayHere page.** The page calls `payhere.startPayment(payload)` (PayHere JavaScript SDK, `sandbox: true` outside
   production). The customer types the card into PayHere's own window. FleetSync never sees it.
4. **Notify (server to server).** PayHere POSTs the result to the notify URL. Payments verifies `md5sig`, merchant,
   amount and currency against the stored attempt, then, **in one database transaction**, updates the attempt and asks
   Orders to record the result (`IOrdersForPayments.RecordPaymentAsync`, which calls the existing
   `TransportOrder.RecordPayment` and writes the `PaymentReceived` / `PaymentFailed` history entry). After the commit,
   Payments publishes `PaymentSucceeded` or `PaymentFailed` (§6).
5. **Return.** PayHere sends the browser to the return URL, `/customer/payments/{paymentNumber}` (the web's existing
   result route). PayHere passes **no status** to the return URL ([Checkout API][checkout]), so:
6. **Result page asks the API.** It polls `GET /api/customer/payments/{paymentNumber}` every 2 s (up to about 60 s)
   until the status is no longer `pending`, then shows success, failure (with "Try again" while the quotation is still
   valid) or "still processing".

Closing the PayHere window (`payhere.onDismissed`) leaves the attempt pending; the page stays on Pay and the customer
can start again (§5.3). The order's status doesn't change.

```mermaid
sequenceDiagram
    autonumber
    actor C as Customer (browser)
    participant W as Web app
    participant P as Payments API
    participant O as Orders (IOrdersForPayments)
    participant DB as PostgreSQL
    participant PH as PayHere

    C->>W: Pay now (ORD-1103)
    W->>P: POST /api/customer/orders/ORD-1103/payments
    P->>O: GetPayableAsync(ORD-1103, companyId)
    O-->>P: payable, 3,750.00 LKR, valid until 30 Dec 18:00
    P->>DB: insert Payment PAY-2026-000123 (pending)
    P-->>W: 201 { paymentNumber, checkout payload + hash }
    W->>PH: payhere.startPayment(payload)
    C->>PH: card details (PayHere window only)
    PH->>P: POST /api/payments/payhere/notify (form, md5sig)
    P->>P: verify md5sig, merchant, amount, currency
    P->>DB: BEGIN
    P->>DB: Payment → succeeded (status_code 2)
    P->>O: RecordPaymentAsync(..., transaction)
    O->>DB: order PaymentStatus → paid, OrderEvent payment-received
    P->>DB: COMMIT
    P-->>PH: 200 OK
    P-)P: publish PaymentSucceeded (after commit)
    PH-->>C: redirect to return URL /customer/payments/PAY-2026-000123
    loop until not pending
        W->>P: GET /api/customer/payments/PAY-2026-000123
        P-->>W: { status: "succeeded", ... }
    end
    W-->>C: Payment successful
```

The return can arrive **before** the notify (PayHere sends both at about the same time). The poll covers that. A
notify that never arrives leaves the attempt pending: the result page says the payment is still being processed and
links to the order; §11 (later) adds the PayHere Retrieval API to settle it.

## 3. Data (`payments` schema)

### Payment (EER PAYMENT + DI-22 PayHere fields), table `payments.Payments`

One row **per attempt**: a failed or abandoned attempt is kept (EER relationship 28: "Failed attempts are kept").

| Column | Type | Notes |
|---|---|---|
| Id | uuid (v7) | PK |
| PaymentNumber | string(20), unique | `PAY-2026-000123`; also PayHere's `order_id`, the web's result-page id and the customer's reference |
| OrderId | uuid | the Orders order (no FK across schemas, ADR-0002) |
| OrderNumber | string(20) | for lists and support; index |
| CustomerCompanyId | uuid | every customer query filters by it; index `(CustomerCompanyId, CreatedAt)` |
| CustomerUserId | uuid | who started it |
| PickupCity, DestinationCity | string(100) | copied at checkout for Payment history ("Nugegoda → Kurunegala") |
| Amount | decimal(18,2) | LKR; the accepted quotation's total at checkout |
| Currency | string(3) | `LKR` only for now |
| Status | string | `PaymentStatus` below |
| PayHerePaymentId | string(30)? | PayHere's `payment_id` from the notify; unique when set |
| StatusCode | int? | last PayHere `status_code` |
| StatusMessage | string(200)? | PayHere's `status_message` (the failure reason the web shows) |
| Method | string(20)? | `VISA`, `MASTER`, `AMEX`… |
| CardLast4 | string(4)? | from the masked `card_no` (`************4564` → `4564`); nothing else of the card |
| CardExpiry | string(4)? | `MMYY`, for the receipt only; may be dropped if the team prefers |
| CreatedAt | timestamptz | checkout started |
| CompletedAt | timestamptz? | first final status (succeeded, failed, cancelled) |
| OrderRecorded | bool | the order took the result (false: §5.4 edge cases) |
| Version | xmin | row version (as on orders) |

### PaymentNotification, table `payments.PaymentNotifications`

Every notify call, for audit and idempotency: Id, PaymentId (null when the attempt is unknown), ReceivedAt, OrderId (as
sent), PayHerePaymentId, StatusCode, Amount and Currency (as sent), SignatureValid (bool), Outcome
(`applied`, `duplicate`, `ignored`, `rejected`) and a short Reason. **Not stored:** `md5sig`, card holder name, card
number, the raw body.

### PaymentStatus

| Value (JSON) | Meaning | From PayHere `status_code` |
|---|---|---|
| `pending` | checkout started, or PayHere said pending | none yet, or `0` |
| `succeeded` | paid | `2` |
| `failed` | declined or failed | `-2` |
| `cancelled` | the customer cancelled on PayHere | `-1` |
| `charged-back` | reversed by the card holder's bank after success | `-3` |
| `expired` | no result within `PendingTimeout`; a newer attempt replaced it (§5.3) | none |
| `refunded` | later (§11), when a refund completes | (Refund API) |

Status codes from the [Checkout API][checkout]: 2 success, 0 pending, −1 canceled, −2 failed, −3 chargedback.
Transitions only move forward: `pending → succeeded | failed | cancelled | expired`, `succeeded → charged-back |
refunded`. An `expired` attempt can still become `succeeded` if PayHere reports success late (the money was taken).

### How the statuses map

| Payments | Order `PaymentStatus` (Orders) | Order history event | Web result page | Web history |
|---|---|---|---|---|
| pending | unchanged (`awaiting-payment`) | — | `pending` | not listed |
| succeeded | `paid` | `payment-received` (amount, PayHere id) | `success` | `paid` |
| failed | `payment-failed` | `payment-failed` | `failed` | `failed` |
| cancelled | unchanged | — | `failed` ("You cancelled the payment") | not listed |
| expired | unchanged | — | `pending` → "not completed" | not listed |
| charged-back | unchanged in this plan (open question 6) | — | — | `paid` with a flag (later) |
| refunded (later) | `refunded` | refund events (later) | — | `refunded` |

### Later tables (sketch only, no migration now)

- **Refund** (EER REFUND, DI-06): Id, PaymentId, Amount, Currency, Status (`requested`, `succeeded`, `failed`), Reason,
  TripNumber (what triggered it), PayHereRefundId (the Refund API's `data`), RequestedAt, CompletedAt, FailureReason.
  One refund per payment (EER 30: 0..1), full amount.
- **Invoice**: built, see "As built (invoices)" (`payments.Invoices` and `payments.InvoiceLines`; the PDF is generated
  on request, not stored).

## 4. API

JSON camelCase, ISO 8601 UTC, ProblemDetails with `errorCode` (`payments.*`). The PayHere payload is the one exception:
its keys are PayHere's own snake_case names, because the JavaScript SDK takes the object as it is.

### 4.1 Start checkout — `POST /api/customer/orders/{orderNumber}/payments`

`RequireCustomer`; the company comes from `CustomerScope` / `ICustomerDirectory`, never from the request. No body.

**201 Created**, `Location: /api/customer/payments/PAY-2026-000123`:

```json
{
  "paymentNumber": "PAY-2026-000123",
  "orderNumber": "ORD-1103",
  "status": "pending",
  "amount": 3750.00,
  "currency": "LKR",
  "checkout": {
    "sandbox": true,
    "merchant_id": "<sandbox merchant id>",
    "return_url": "http://localhost:5173/customer/payments/PAY-2026-000123",
    "cancel_url": "http://localhost:5173/customer/quotations/ORD-1103/pay",
    "notify_url": "https://<public-host>/api/payments/payhere/notify",
    "order_id": "PAY-2026-000123",
    "items": "Transport order ORD-1103",
    "amount": "3750.00",
    "currency": "LKR",
    "hash": "<uppercase MD5, §7.1>",
    "first_name": "Dilini",
    "last_name": "Perera",
    "email": "orders@lankatiles.lk",
    "phone": "0772145590",
    "address": "No. 215, Nawala Road",
    "city": "Nugegoda",
    "country": "Sri Lanka",
    "custom_1": "ORD-1103"
  }
}
```

- All fields PayHere marks required are present ([Checkout API][checkout]: merchant_id, return_url, cancel_url,
  notify_url, first_name, last_name, email, phone, address, city, country, order_id, items, currency, amount, hash).
  Billing name, email and phone come from the customer's account; address and city from the order's pickup (open
  question 5).
- `amount` in the payload is a **string with exactly two decimals and no thousands separator**, the same text that is
  hashed.
- Starting again while a recent attempt is still pending returns **200** with that same attempt (same number, payload
  and hash), so double clicks and refreshes don't create attempts (§5.3).

| Status | errorCode | When |
|---|---|---|
| 403 | `orders.customer_profile_missing` | no company or a deactivated account (as the other customer endpoints) |
| 404 | `orders.not_found` | unknown order or another company's |
| 409 | `payments.already_paid` | the order is paid |
| 409 | `payments.not_payable` | not accepted (pending review, quoted, declined, cancelled…); extension `orderStatus` |
| 409 | `payments.quotation_expired` | the accepted quotation is past its `validUntil` (DI-47) |
| 503 | `payments.gateway_unavailable` | PayHere isn't configured in this environment (no merchant id or secret) |

### 4.2 PayHere notify — `POST /api/payments/payhere/notify`

`AllowAnonymous` (PayHere doesn't log in); protected by the **md5sig check** (§7.2), a rate limit and the rules in §5.
Body: `application/x-www-form-urlencoded` with PayHere's fields: `merchant_id`, `order_id`, `payment_id`,
`payhere_amount`, `payhere_currency`, `status_code`, `md5sig`, `custom_1`, `custom_2`, `method`, `status_message`, and
for card payments `card_holder_name`, `card_no` (masked), `card_expiry` ([Checkout API][checkout]).

| Response | When |
|---|---|
| 400 (empty) | **only** when the body can't be read as a form, or a signed field is missing (`merchant_id`, `order_id`, `payhere_amount`, `payhere_currency`, `status_code`, `md5sig`); logged as a warning, nothing recorded |
| 200 (empty) | **everything else**: verified and applied; a duplicate or an ignored backward move; and **rejected** calls (signature invalid, unknown merchant, unknown `order_id`, amount or currency mismatch, unknown `status_code`, `payment_id` already on another payment), which are recorded in `PaymentNotifications` as `rejected`, logged as a warning, and change nothing |

Rejected calls get 200 on purpose (team decision, slice 1): a 4xx tells a prober which check failed and makes PayHere
retry a call that will never pass; the record and the warning log are how a real problem is found.

Not in OpenAPI's customer section; documented here and in the Postman collection (§8).

### 4.3 Payment status (result page) — `GET /api/customer/payments/{paymentNumber}`

`RequireCustomer`, company-scoped (another company's payment is 404 `payments.not_found`).

```json
{
  "paymentNumber": "PAY-2026-000123",
  "orderNumber": "ORD-1103",
  "status": "succeeded",
  "amount": 3750.00,
  "currency": "LKR",
  "method": "VISA",
  "cardLast4": "1292",
  "reference": "320025071278",
  "failureReason": null,
  "createdAt": "2026-12-23T09:41:02Z",
  "completedAt": "2026-12-23T09:42:10Z",
  "quotationValidUntil": "2026-12-30T12:30:00Z",
  "invoiceNumber": null
}
```

`reference` is PayHere's `payment_id` (null until the notify); `failureReason` is PayHere's `status_message` for a
failed attempt, or "You cancelled the payment." for a cancelled one; `invoiceNumber` is the payment's invoice
("INV-2026-000001") once issued, null otherwise (see "As built (invoices)").
The web maps `succeeded → success`, `failed | cancelled → failed`, `pending | expired → pending`.

### 4.4 Payment history — `GET /api/customer/payments?status=&period=&page=&pageSize=`

`RequireCustomer`, company-scoped. `status`: `all` (default), `paid`, `failed`, `refunded`; `period`:
`last-3-months` (default), `last-6-months`, `this-year` (Sri Lankan calendar, as the web's filters); 20 per page, max 100.
Lists succeeded, failed and (later) refunded attempts, newest first; pending, cancelled and expired ones are left out.

```json
{
  "items": [
    {
      "paymentNumber": "PAY-2026-000123",
      "orderNumber": "ORD-1103",
      "createdAt": "2026-12-23T09:41:02Z",
      "completedAt": "2026-12-23T09:42:10Z",
      "pickupCity": "Kurunegala",
      "destinationCity": "Kurunegala",
      "amount": 3750.00,
      "status": "paid",
      "reference": "320025071278",
      "failureReason": null,
      "invoiceNumber": null
    }
  ],
  "page": 1,
  "pageSize": 20,
  "totalCount": 1,
  "kpis": {
    "paidThisMonth": { "amount": 3750.00, "count": 1 },
    "lastPayment": { "amount": 3750.00, "orderNumber": "ORD-1103", "paidAt": "2026-12-23T09:42:10Z" },
    "failedThisMonth": 0,
    "paidThisYear": { "amount": 3750.00, "orderCount": 1 }
  }
}
```

KPIs are over all of the company's payments whatever the filters (as the web's `PaymentKpis`), month and year in Sri
Lankan time. Each row's `invoiceNumber` is filled once the payment's invoice is issued (see "As built (invoices)").

### 4.5 Policies

| Endpoint | Policy |
|---|---|
| start checkout, payment status, payment history | `RequireCustomer` + company scope in every query |
| PayHere notify | `AllowAnonymous` + md5sig + rate limit |
| (later) coordinator view of an order's payments, refunds | `RequireOperations`; Fleet Owner read-only GETs only |

## 5. Rules

### 5.1 Payable

An order is payable when it is **Accepted**, its payment is `awaiting-payment` or `payment-failed`
(`TransportOrder.CanRecordPayment`), and the accepted quotation's `validUntil` hasn't passed (**DI-47**, proposed
default: after that the coordinator sends a new quotation). The amount is the accepted quotation's total; the client
never sends an amount.

### 5.2 Applying a notify (idempotent)

In order, for each call:

1. Parse the form; compute `md5sig` (§7.2); compare in constant time. Wrong → 200, record `rejected` (§4.2).
2. `merchant_id` must be ours; `order_id` must be a known payment number. Otherwise 200, `rejected`.
3. `payhere_amount` must equal the attempt's `Amount` (as decimals) and `payhere_currency` its `Currency`. Otherwise
   200, `rejected` and a warning log: a tampered or mismatched payment is never applied.
4. Map `status_code` to the new status. If the attempt already has it (PayHere called twice), answer 200, record
   `duplicate`, change nothing. A backward move (e.g. `failed` after `succeeded`) is ignored: 200, `ignored`.
5. Otherwise, in one transaction (§6.1): update the attempt (status, PayHere id, code, message, method, last 4,
   `CompletedAt`), and for `succeeded` / `failed` call `RecordPaymentAsync`. Commit, then publish the event.

The attempt's row version (xmin) settles two notify calls racing: the loser reloads once and goes through step 4 again.
A unique index on `PayHerePaymentId` stops one PayHere payment being attached to two attempts.

### 5.3 Attempts

- At most one **open** attempt per order. Starting checkout within `Payments:PendingTimeoutMinutes` (15) of an open
  attempt returns it (§4.1). After that the old one becomes `expired` and a new attempt (new `order_id`) is created,
  because PayHere `order_id`s must not be reused for a new payment.
- A failed or cancelled attempt never blocks a new one while the order is payable.

### 5.4 Edge cases

| Case | Handling |
|---|---|
| Success arrives after the attempt `expired` | Accept it (money was taken): attempt `succeeded`, order recorded if still payable |
| Success arrives but the order is no longer payable (paid by another attempt, or cancelled meanwhile) | Attempt `succeeded`, `OrderRecorded = false`, error log; shown to coordinators later and refunded (§11). Rare: §5.3 keeps one open attempt |
| Success after the quotation's `validUntil` | Accept it: the validity is checked when checkout starts, not when PayHere answers |
| Charge-back (−3) after success | Attempt `charged-back`; order unchanged; warning log (open question 6) |
| Notify never arrives | Attempt stays pending; the result page says "still processing"; settled later by the Retrieval API or support |

## 6. Contracts (KAN-393)

### 6.1 `IOrdersForPayments` (Orders.Contracts, new)

```
Task<PayableOrder?> GetPayableAsync(string orderNumber, Guid customerCompanyId, CancellationToken ct)
    // null: unknown or another company's order (→ 404)
PayableOrder(OrderId, OrderNumber, OrderStatus (kebab text), PaymentStatus (kebab text), IsPayable,
             Amount, Currency, QuotationNumber, QuotationValidUntil, PickupAddress, PickupCity, DestinationCity,
             CustomerContact (name, email, phone))

Task<OrderPaymentResult> RecordPaymentAsync(Guid orderId, bool succeeded, string payHerePaymentId,
                                            DateTimeOffset at, DbTransaction transaction, CancellationToken ct)
OrderPaymentResult: Success | Failed(errorCode: not_found | not_payable | concurrent_change)
```

`RecordPaymentAsync` calls the existing `TransportOrder.RecordPayment(succeeded, reference, now)`, so the order's
`PaymentStatus` and its `payment-received` / `payment-failed` history entries stay exactly as today (the customer
dashboard's recent payments, KAN-253, read those entries). Read-only lookups use `AsNoTracking`.

**Shared transaction: the existing pattern.** Trips already does this with Orders and Fleet: `TripTransactions`
(Trips) opens the transaction and passes its `DbTransaction` to `IOrdersForTrips` / `IOdometerRecorder`, which join it
with `OrdersDbContext.CreateOnTransactionAsync` / `FleetDbContext.CreateOnTransactionAsync` (all modules share one
PostgreSQL database, each in its own schema). Payments follows it: a `PaymentTransactions` class in Payments opens the
transaction on `PaymentsDbContext`, saves the attempt and passes the transaction to `RecordPaymentAsync`; it commits only
when both succeed. Two consequences, both already true for Trips:

- A context created on the shared transaction has **no `OrderStatusInterceptor`**, so Orders doesn't publish
  `OrderStatusChanged` for these saves. That is fine here: recording a payment doesn't change the order's status (it
  stays Accepted); `PaymentSucceeded` (below) announces it instead.
- If the order rejects the change (`not_payable`), the attempt is still saved as `succeeded` with
  `OrderRecorded = false` in a second, Payments-only save (§5.4), because the money was taken.

### 6.2 What Payments publishes (Payments.Contracts)

`IPaymentEventHandler<T>` (same style as `ITripEventHandler<T>` and `IOrderEventHandler<T>`), published after commit:

| Event | Fields | Who handles it |
|---|---|---|
| `PaymentSucceeded` | PaymentId, PaymentNumber, OrderId, OrderNumber, CustomerCompanyId, Amount, Currency, OccurredAt | Notifications (later: "Payment received" email and in-app); Chat (room shows "paid"); Trips needs nothing (it reads `PaymentStatus` from Orders) |
| `PaymentFailed` | same, plus Reason | Notifications (later) |
| `RefundCompleted` (later) | PaymentNumber, OrderNumber, Amount, OccurredAt | Notifications, Orders (→ `refunded`) |

Read contracts: `IInvoiceLookup` (built with invoices: invoice numbers by order id for one company, used by the
customer dashboard's recent payments; Orders references `Payments.Contracts`, which references nothing). Later, only
when a screen needs it: `IPaymentsForReports` (Reports' orders-payments report reads Orders today).

## 7. Security

### 7.1 Checkout hash (server only)

From PayHere's [Checkout API][checkout] and [JavaScript SDK][jssdk] pages:

```
hash = UPPER( MD5( merchant_id + order_id + amount + currency + UPPER( MD5( merchant_secret ) ) ) )
```

`amount` formatted with two decimals and no thousands separator (`3750.00`; .NET `ToString("0.00",
CultureInfo.InvariantCulture)`). PayHere says the hash must not be generated on the client, because that exposes the
merchant secret; it is built in `IPayHereSigner` and only the result goes to the browser.

### 7.2 Notify signature

From the [Checkout API][checkout] ("Verifying the Payment Status"):

```
md5sig = UPPER( MD5( merchant_id + order_id + payhere_amount + payhere_currency + status_code + UPPER( MD5( merchant_secret ) ) ) )
```

Use the posted values **as received** (the exact `payhere_amount` text) when computing it; compare with the posted
`md5sig` in constant time. Only then compare the amount and currency with the stored attempt (§5.2 step 3). MD5 is
PayHere's choice, not ours; the secret never leaves the server, and the amount check stops a valid signature for a
different amount being reused.

### 7.3 Secrets and configuration

`Payments:PayHere` options: `MerchantId`, `MerchantSecret`, `Sandbox` (true except production), `NotifyUrl`,
`ReturnUrl` / `CancelUrl` templates (`{paymentNumber}`, `{orderNumber}`), `PendingTimeoutMinutes`.

- **Merchant secret**: `dotnet user-secrets` on developer machines (`Payments:PayHere:MerchantSecret` in
  `FleetSync.Api`), the VM's `.env` as `Payments__PayHere__MerchantSecret` in the hosted environments. Never in
  `appsettings*.json`, git, the web app, Postman collections committed to the repo, or logs.
- **Both id and secret missing** (any environment, Production included): the API **starts with Payments disabled**.
  Checkout answers 503 `payments.gateway_unavailable`, notify records every call as `rejected` (200), and one warning
  is logged at startup ("Payments is disabled in {Environment}: …", naming the settings, never a value).
- **Settings given** are validated strictly, and a mistake stops the API at startup: only one of id and secret set,
  a merchant id that isn't digits, or (Production) a `NotifyUrl` that isn't an absolute https URL.
- The merchant secret is **per domain or app**: PayHere issues it after the domain is added and approved (up to
  24 hours), and checkout must come from that domain ([Checkout API][checkout], Prerequisites). Each environment's web
  domain needs its own secret (open question 2).
- The refund API (later) uses a separate App ID / App Secret, with the same handling.
- `Payments:Invoice` options (not secret): `CompanyName`, `CompanyAddress`, `CompanyPhone`, `CompanyEmail` for the
  invoice header (an empty one is left out of the PDF; nothing is hard-coded) and `BackfillOnStartup` (default true).

### 7.4 What is logged

Logged: payment number, order number, PayHere `payment_id`, `status_code`, the verification outcome and the
`PaymentNotifications.Outcome`. **Never logged:** merchant secret, hash, `md5sig`, card holder name, card number (even
masked), card expiry, the customer's email or phone, or raw notify bodies. Warnings for rejected notifies (bad
signature, amount mismatch), for a charge-back, and for `OrderRecorded = false` on a success ("Payment {PaymentNumber}
succeeded but order {OrderNumber} could not be marked paid ({ErrorCode}). Follow up for a refund.").

### 7.5 Other

- Notify gets its own rate-limit policy (fixed window, e.g. 60 per minute per IP), separate from the auth limiter.
- HTTPS only for the notify URL in hosted environments. PayHere's notify source IPs aren't published in the pages read,
  so the signature is the protection, not an IP allow list.
- The customer endpoints never trust anything from the browser except the order number (company from the token,
  amount from Orders).

## 8. Local testing

1. **Sandbox account**: register at sandbox.payhere.lk (a sandbox account can't become live —
   [Sandbox and testing][sandbox]). Under Integrations, take the Merchant ID; add the domain or app you test from and
   wait for approval to get the merchant secret ([Checkout API][checkout]). Put both in user secrets.
2. **Notify URL**: PayHere can't reach localhost ("You cannot test the payment notification on localhost",
   [Checkout API][checkout]). Run `ngrok http 5215` and set `Payments:PayHere:NotifyUrl` to
   `https://<id>.ngrok-free.app/api/payments/payhere/notify` (user secrets; the ngrok host changes per run unless
   reserved).
3. **Test cards** ([Sandbox and testing][sandbox]; any name, CVV and future expiry):

   | Result | Visa | Mastercard | Amex |
   |---|---|---|---|
   | Success | 4916217501611292 | 5307732125531191 | 346781005510225 |
   | Insufficient funds | 4024007194349121 | 5459051433777487 | 370787711978928 |
   | Limit exceeded | 4929119799365646 | 5491182243178283 | 340701811823469 |
   | Do not honor | 4929768900837248 | 5388172137367973 | 374664175202812 |
   | Network error | 4024007120869333 | 5237980565185003 | 373433500205887 |

4. **Notify from Postman** (no ngrok needed): start a checkout to get a pending `PAY-…` number, then
   `POST http://localhost:5215/api/payments/payhere/notify`, body *x-www-form-urlencoded* with `merchant_id`,
   `order_id` (the payment number), `payment_id` (any number, e.g. `320025071278`), `payhere_amount` (`3750.00`),
   `payhere_currency` (`LKR`), `status_code` (`2`), `method` (`VISA`), `status_message`, `card_no`
   (`************1292`) and `md5sig` = `{{md5sig}}` from this pre-request script. The secret lives in a **local**
   Postman environment variable (type *secret*), never in a committed collection:

   ```js
   const id = pm.environment.get('payhereMerchantId');
   const secret = pm.environment.get('payhereMerchantSecret');
   const orderId = pm.environment.get('paymentNumber');
   const amount = '3750.00', currency = 'LKR', status = '2';
   const secretHash = CryptoJS.MD5(secret).toString().toUpperCase();
   pm.environment.set('md5sig', CryptoJS.MD5(id + orderId + amount + currency + status + secretHash).toString().toUpperCase());
   ```

   Then send it again (duplicate → 200, nothing changes), with a wrong `md5sig` (200, recorded `rejected`, nothing changes) and
   with `payhere_amount` `1.00` re-signed (200, `rejected`, amount mismatch). Leave out `md5sig` to see the 400.
5. Integration tests never call PayHere: they post signed notifies to the API with a test merchant secret.

## 9. Migration

New schema `payments` and a first migration (`InitialPayments`: `Payments`, `PaymentNotifications`, the payment-number
sequence, indexes), with its own history table `payments.__EFMigrationsHistory` (ADR-0002). Like every migration it is
**applied to the shared Supabase database only from `main`, by Thamod, Senuth or Prasad** (ADR-0003); feature branches
use a local database. No Orders migration is needed: `IOrdersForPayments` uses existing columns.

## 10. Tests

- **Unit**: hash and md5sig against PayHere's documented formula (fixed inputs, known output), amount formatting
  (`3750` → `3750.00`, no separators), status-code mapping, forward-only transitions, payable rule incl. DI-47, attempt
  reuse within the timeout, history period bounds in Sri Lankan time.
- **Integration (PostgreSQL)**: checkout for a payable order (201) and every 409/404/403; notify success → order paid
  with a `payment-received` event in the same transaction; failure → `payment-failed`; duplicate notify (no second
  event); bad signature and amount mismatch (200, recorded `rejected`, nothing changes); a missing signed field (400); a notify racing another (row version); order
  cancelled before success (`OrderRecorded = false`); company scoping on status and history; 401 without a token, 403
  for a coordinator.

## As built (slice 1, KAN-269 / KAN-270)

Slices 1 and 2 of §12 were built together: checkout, notify, payment status **and** payment history with KPIs.

**Code.** `Modules/Payments/FleetSync.Modules.Payments` (schema `payments`, migration `InitialPayments`):

- `Domain`: `Payment` (attempt; `Start`, `Expire`, `ApplyResult`, `MarkOrderRecorded`; `xmin` row version),
  `PaymentNotification` (one row per notify call), `PaymentRules` (status-code map, forward-only `Decide`, card last 4).
- `Application/Checkout`: `CheckoutRules` (payable incl. DI-47, reuse within `Payments:PendingTimeoutMinutes`, default
  15; the signed payload), `CheckoutService` (a unique-index race returns the winning attempt).
- `Application/Notify`: `NotifyForm` / `NotifyRules` (signature, merchant, amount and currency checks), `NotifyService`
  (§5.2; retries once on a row-version conflict; publishes after commit).
- `Application/CustomerPayments`: status and history (`PaymentHistoryStatuses`, `PaymentHistoryPeriods` in Sri Lankan
  dates, KPIs over the company's payments whatever the filters).
- `Endpoints`: `POST /api/customer/orders/{orderNumber}/payments` (201 new / 200 reused), `GET /api/customer/payments`,
  `GET /api/customer/payments/{paymentNumber}` (all `RequireCustomer`, company from the token), and
  `POST /api/payments/payhere/notify` (anonymous, antiforgery off, rate limit `payments-notify`,
  `Payments:NotifyPermitLimit` per minute per IP, default 60).
- Orders: `IOrdersForPayments` / `OrdersForPayments` (`Application/ForPayments`). `RecordPaymentAsync` joins the
  Payments transaction through `OrdersDbContextOptions.CreateOnTransactionAsync`, like Trips; new error code
  `orders.not_payable`.
- Payments.Contracts: `PaymentSucceeded`, `PaymentFailed`, `IPaymentEventHandler<T>`; published after commit by
  `PaymentEventPublisher` (no handlers yet).
- `PayHereOptions` gained `NotifyUrl`, `ReturnUrl` (`{paymentNumber}`) and `CancelUrl` (`{orderNumber}`), defaulting to
  the local API and web. Without a merchant id and secret Payments is disabled (503 on checkout, one startup warning
  from `PayHereStartupCheck`) in every environment, Production included; settings that are given are validated
  strictly (both or neither, digits-only id, and in Production an https `NotifyUrl`, or the API won't start).

**Migration.** `InitialPayments` creates schema `payments` (`Payments`, `PaymentNotifications`, `payment_number_seq`,
`payments.__EFMigrationsHistory`). Like every module schema, the API's database user gets its rights by **owning** the
schema and its objects; the repo has no grants script and no default privileges. So apply it **with the API's own
connection string** (locally the user-secrets user, e.g. `fleetsync`; on Supabase and Azure the API's user). Applied
as another role, checkout fails with `42501: permission denied for schema payments`; this happened on a local
database applied as `postgres` and was fixed by moving ownership to the API's user (SQL in
`docs/runbooks/database-migrations.md`, "Apply as the API's database user"). `payments` is now listed in that runbook's
module table and in `docs/runbooks/supabase-database.md`.

**Differences from the plan above.**

| Plan | As built | Why |
|---|---|---|
| §3 `CardExpiry` column | dropped | not needed for the receipt; one less card detail stored (§7.4) |
| §3 Payment columns | added `QuotationValidUntil` | the result page shows until when a failed payment can be retried, without asking Orders |
| §4.2 rejected notify → 400 | 200, recorded `rejected`; 400 only for an unreadable form or a missing signed field | team decision (above) |
| §6.1 `PayableOrder` | added `ContactPhone` (the order's customer phone) | PayHere requires a phone; used when the account has none (open question 5) |
| §6.1 `IsPayable` | Accepted + awaiting payment / payment failed + an accepted quotation; **validity is not part of it** | `CheckoutRules` checks `QuotationValidUntil` itself so it can answer `payments.quotation_expired` rather than `not_payable` |
| §6.2 `PaymentSucceeded` fields | also `CustomerUserId` and `OrderRecorded`; `PaymentFailed` has `Reason` | Notifications needs whom to tell; a handler must know when the order wasn't marked paid |
| §7.3 Production refuses to start without the merchant id and secret | starts with Payments disabled (503 on checkout) and one startup warning; given settings still validated strictly | team decision: a hosted VM without PayHere settings must keep serving everything else |
| §7.4 `OrderRecorded = false` → error log | warning log naming the payment and order number, "Follow up for a refund." | team decision; refunds are slice 4 |
| §4.2 OpenAPI | the notify route is in OpenAPI (tag "PayHere") with the form fields in its description, without `Accepts(...)` | `Accepts` acts as a routing content-type constraint: a JSON body would match no endpoint and get the fallback 401 instead of 400 |

**Tests.** Unit: `FleetSync.Modules.Payments.UnitTests` (`PaymentRulesTests`, `CheckoutRulesTests`,
`NotifyRulesTests`, `PaymentHistoryRulesTests`, plus the slice 0 signature and options tests). Integration:
`FleetSync.IntegrationTests/Payments/PaymentsApiTests` (checkout 201/200/409/404/403/401/503, attempt expiry; notify
success, failure and retry, duplicate and ignored, wrong signature, wrong amount, unknown `order_id`, success on an
order that can no longer be paid → `OrderRecorded = false`, missing field and non-form 400; status and history
scoping; history filters and KPIs). The test factory configures a fake merchant id and secret.

**Not built yet (at slice 1):** refunds, invoices (built later, see "As built (invoices)"), the web pages (slice 3),
event handlers.

## As built (invoices, KAN-269)

Closes Q8 (open question 3) with the team's decisions:

| Decision | As built |
|---|---|
| Title | "Invoice", not "Tax invoice": no VAT, no TIN, no tax lines |
| How many | One invoice per paid order, for the succeeded payment the order recorded. Unique indexes on `PaymentId` and `OrderId` make a second one impossible |
| When | Issued after a successful notify (`InvoiceOnPaymentSucceeded`, an `IPaymentEventHandler<PaymentSucceeded>`, only when `OrderRecorded`). No invoice for a failed or cancelled attempt, or for a success the order couldn't take (refund case) |
| Number | `INV-{year}-{6+ digits}` (`INV-2026-000001`) from its own sequence `payments.invoice_number_seq`, not the order or payment number. The year is the Sri Lankan year of the payment. A number taken by a lost race is skipped, so gaps are possible |
| Date | The invoice's issued date is the payment's `CompletedAt` (also for backfilled invoices) |
| Content | Copied onto the invoice when issued (so it stays as issued): billed to (company, contact name, email), trip (route, addresses, pickup date and time, cargo and weight, quotation number), one charge per accepted-quotation line (label, detail, amount), total paid, card brand and last 4, our payment number as the reference. Read once from Orders through `IOrdersForPayments.GetInvoiceDetailsAsync`. If the lines don't add up to the amount paid, no invoice is issued and a warning is logged |
| PDF | QuestPDF (Community licence, as Reports), A4, generated on each download (not stored): navy band with a green line, the FleetSync logo (`apps/web/src/assets/logo-icon.svg`, embedded unchanged) with "Fleet" navy and "Sync" green, the company details from `Payments:Invoice:*` (an empty one is left out), "Invoice" with a green "Paid" badge, a grey box with invoice no., issued date and order number, Billed to and Trip columns, a table with a navy header (Description, Detail, Amount (LKR)), "Total paid" under a green line, a bordered payment box (Method "Card · PayHere", Card "VISA ending 1292", Paid on, Reference) and a grey footer ("Thank you for choosing FleetSync…", "Page 1 of 1"). Sri Lankan dates and times; amounts with two decimals and thousands separators |
| Download | `GET /api/customer/invoices/{invoiceNumber}/pdf` (`RequireCustomer`, the caller's company only; another company's or an unknown invoice is 404 `payments.invoice_not_found`), `application/pdf`, file name `Invoice_INV-2026-000001.pdf`. Any colleague in the paying company may download it |
| Invoice number elsewhere | `invoiceNumber` on payment status and history; the customer dashboard's recent payments (`invoiceId`) through `IInvoiceLookup` |

**Tables** (migration `AddInvoices`): `payments.Invoices` (InvoiceNumber unique, PaymentId unique, OrderId unique,
PaymentNumber, OrderNumber, CustomerCompanyId, IssuedAt, Total, Currency, the copied billed-to, trip and card fields,
CreatedAt; index on CustomerCompanyId + IssuedAt) and `payments.InvoiceLines` (key InvoiceId + SortOrder, Label, Detail,
Amount; cascade with its invoice). Applied locally as the API's own user `fleetsync`, so it owns the new tables and the
sequence (no ownership fix needed, unlike slice 1).

**Idempotency**: `InvoiceIssuer.IssueAsync(paymentId)` returns the existing invoice when there is one; two issuers racing
both try to insert, the unique index lets one win, and the other catches the unique violation (23505) and returns the
winner's invoice.

**Backfill**: `InvoiceBackfill` (a background service) runs `InvoiceIssuer.IssueMissingAsync` once at each startup:
every succeeded payment with `OrderRecorded` and no invoice gets one, oldest first, through the same issuer. It skips
payments that already have one, so running it again is safe; it never delays or stops startup (a failure is logged and
retried at the next start). Off with `Payments:Invoice:BackfillOnStartup = false` (the integration tests call it
directly). It also covers an invoice whose handler failed after a notify. On the local database it issued
`INV-2026-000001` (ORD-1103) and `INV-2026-000002` (ORD-1105).

**Tests**: unit (`InvoiceRulesTests`: numbering and the Sri Lankan year boundary, the issue decision including
already-issued, not paid and refund case, the line mapping and the copied fields; `InvoicePdfTests`: the PDF renders on
one page and its text, read back with PdfPig, contains the invoice number, lines, total, card, dates and company
details, empty company details left out, amount and date formatting). Integration
(`FleetSync.IntegrationTests/Payments/InvoicesApiTests`): a successful notify issues one invoice shown on status and
history, a repeated notify and the backfill never issue a second, the backfill issues a missing one dated at the
payment, a failed payment gets none, the dashboard shows the number, the paying company (and a colleague) downloads
the PDF, another company's invoice and an unknown one are 404, a coordinator gets 403 and an anonymous caller 401.

**Not built**: a JSON invoice endpoint (`GET /api/customer/invoices/{invoiceNumber}`; the web preview can use the PDF or
ask for it later), storing the PDFs, a "Refunded" badge (comes with refunds), the web download (separate PR).

## 11. Later (plans only)

### Refunds (DI-06, DI-22)

- **Trigger**: Payments handles `TripCancelled` (Trips.Contracts) when `AwaitsRefund` is true (the order was paid and
  Orders wrote `refund-pending`). It creates a `Refund` for the order's succeeded payment, full amount.
- **PayHere Refund API** ([Refund API][refund]): get an OAuth token with client credentials
  (`POST /merchant/v1/oauth/token`, Basic auth with Base64 `AppID:AppSecret`), then
  `POST /merchant/v1/payment/refund` with `{ "payment_id", "description" }` (no `amount` for a full refund). Response
  `status` 1 success, 0 error initiating, −1 failed; `data` is PayHere's refund number. Live use needs the domain and
  the server IP whitelisted by PayHere; limit 20 requests per 10 s.
- **After success**: Orders moves the order from `paid` to `refunded` (a new `IOrdersForPayments.RecordRefundAsync`,
  new domain method, history "Refunded"); `RefundCompleted` is published; history shows `refunded`.
- **Failure**: retried by a background runner with backoff; after N failures shown to coordinators. Same idempotency
  rules (one refund per payment).

### Invoice PDF (Q8)

Built: see "As built (invoices)". Still later: a refunded order keeps its invoice and should show a "Refunded" badge
(with refunds); storing PDFs through Documents if the team wants them kept rather than generated on request.

## 12. Delivery slices (one PR each)

1. **Checkout and notify** (KAN-393 contracts + KAN-267): module skeleton, `payments` schema and migration,
   `IOrdersForPayments`, start checkout, notify, payment status, Postman requests, tests.
2. **Payment history** with KPIs.
3. **Web**: Pay page calls checkout and the JS SDK, result page polls, history page; Accept goes back to the payment
   page (the `TODO(Payments)` from KAN-278).
4. **Refunds** (after the team confirms the Refund API key and IP whitelisting).
5. **Invoices**: done (KAN-269, "As built (invoices)"); the web download follows in its own PR.

## 13. Open questions for the team

| # | Question | Proposed default |
|---|---|---|
| 1 | Who owns the PayHere **sandbox** account (and later the live one), and who holds the merchant secret? | Dissanayake creates the sandbox account and shares the secret only through user secrets / the VM `.env`; live account by the supervisor's decision |
| 2 | The **notify URL** and web domain on Azure: which public HTTPS host, and which domains get a merchant secret? | Notify on the API VM's HTTPS host (`/api/payments/payhere/notify`); one merchant secret per web domain (local, demo, production) |
| 3 | ~~**Invoice format and numbering** (Q8)~~ **Closed** (KAN-269) | Decided: title "Invoice" (no VAT or TIN), one invoice per paid order issued on success, `INV-{year}-{6 digits}` from its own sequence with the payment's Sri Lankan year, one charge per quotation line then "Total paid", PDF via QuestPDF. See "As built (invoices)" |
| 4 | **DI-47**: is an accepted quotation payable after its `validUntil`? | No: payable until `validUntil`; after that the coordinator sends a new quotation |
| 5 | PayHere requires billing name, email, phone, address and city: which ones? | The signed-in customer's name, email and phone; the order's pickup address and city; country "Sri Lanka" |
| 6 | **Charge-backs** (`status_code` −3): what happens to the order and trip? | Record it on the payment and alert coordinators; no automatic order change |
| 7 | Payment notifications (email / in-app) | Handled by Notifications from `PaymentSucceeded` / `PaymentFailed`, in its own plan |

[checkout]: https://support.payhere.lk/api-&-mobile-sdk/checkout-api
[jssdk]: https://support.payhere.lk/api-&-mobile-sdk/javascript-sdk
[refund]: https://support.payhere.lk/api-&-mobile-sdk/refund-api
[sandbox]: https://support.payhere.lk/sandbox-and-testing
