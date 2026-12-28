# FleetSync — Customer Payments: manual test cases (KAN-271)

Manual test cases for the customer Payments feature: starting a PayHere checkout, PayHere's notify (the result PayHere
posts to the API), the payment result page, payment history with its KPI cards, and the web flow in the PayHere
sandbox. Fill in the **Result** column as you run them (✅ Pass / ❌ Fail + a note).

| | |
| --- | --- |
| **Code under test** | API: `main` at `0da1c0a` (#93, KAN-269/270). Web: `feat/KAN-268-web-payments` (on `main` the Payment pages are still mock data) |
| **Environment** | API on `http://localhost:5215` (Development, .NET 10); web on `http://localhost:5173` (`npm run dev:web`) |
| **Database** | Local PostgreSQL 18, `fleetsync_dev` on `127.0.0.1`. **Never** run these against Supabase (ADR-0003) |
| **Method** | API: HTTP calls (Postman, `FleetSync.Api.http` or `curl`) with a bearer token; notify as a form post. Web: by hand in the browser with the PayHere sandbox |
| **Design** | [payments-module-plan.md](../design/payments-module-plan.md) §4 (API), §5 (rules), §7 (security), "As built (slice 1)" |
| **Last updated** | 2026-12-24 |

## Summary

| Area | Needs branch | Cases | Result |
| --- | --- | ---: | --- |
| 1. Start checkout | `main` | 12 | |
| 2. PayHere notify | `main` | 13 | |
| 3. Payment status | `main` | 5 | |
| 4. Payment history and KPIs | `main` | 8 | |
| 5. Web flow (PayHere sandbox) | API: `main`; web: `feat/KAN-268-web-payments` | 12 | |
| | | **50** | |

**Expected result** gives the HTTP status and, where there is one, the ProblemDetails `errorCode`. 401 and 403 on
`/api/customer/*` come from the `RequireCustomer` policy and carry no Payments error code. Notify answers with an
**empty body**: 400 only when the form can't be read or a signed field is missing; **200 for everything else**,
including calls it rejects (those are recorded in `payments."PaymentNotifications"` with `Outcome` `Rejected` and a
`Reason`, logged as a warning, and change nothing).

## Test setup

### Accounts and orders

Development only. Set `Auth:DevTestAccounts:Password` in User Secrets and restart the API (see
[auth-module.md](../runbooks/auth-module.md)). Get a token with `POST /api/auth/login` and send it as
`Authorization: Bearer <accessToken>`.

| Role | Email | Used for |
| --- | --- | --- |
| Customer | `customer@fleetsync.local` | Company "FleetSync Test Customer (Pvt) Ltd". Pays for its orders |
| Second customer | registered at `/auth/register` and approved by the admin (as in [orders-quotations-test-cases.md](orders-quotations-test-cases.md), "Test data") | Another company: the 404 and scoping cases |
| Operational Coordinator | `coordinator@fleetsync.local` | Sends the quotations; the 403 cases |

**An accepted order** (most cases): place an order as the customer, send a quotation as the coordinator (as in
[orders-quotations-test-cases.md](orders-quotations-test-cases.md), "An order with a quotation"), then
`POST /api/customer/orders/{orderNumber}/quotation/accept`. The order is now `accepted`, payment `awaiting-payment`.
Use a **new** accepted order for each case that pays it. The seeded development orders have no customer company, so
they can't be paid.

### PayHere sandbox

1. Register at `https://sandbox.payhere.lk` (a sandbox account can't become a live one). Under **Integrations**, note
   the Merchant ID, add the domain you test from (`localhost`) and wait for its approval to get the **merchant secret**.
   The secret is per domain.
2. Put both in the API's User Secrets (never in `appsettings*.json`, git, the web app, Postman collections committed to
   the repo, or a ticket):

   ```
   dotnet user-secrets set "Payments:PayHere:MerchantId" "<your sandbox merchant id>" --project apps/api/src/FleetSync.Api
   dotnet user-secrets set "Payments:PayHere:MerchantSecret" "<your sandbox merchant secret>" --project apps/api/src/FleetSync.Api
   ```

   `Payments:PayHere:Sandbox` defaults to `true`. Restart the API. Without the id and secret the API still starts,
   logs one warning ("Payments is disabled in Development: …") and checkout answers 503 (case CO10).
3. The `payments` schema must be owned by the API's database user (apply migrations with the API's own connection
   string; see [database-migrations.md](../runbooks/database-migrations.md), "Apply as the API's database user").
   Otherwise checkout fails with `42501: permission denied for schema payments`.

### Notify URL (ngrok)

PayHere can't post to localhost. For the web flow (area 5):

1. Run `ngrok http 5215` and copy the `https://<id>.ngrok-free.app` address.
2. `dotnet user-secrets set "Payments:PayHere:NotifyUrl" "https://<id>.ngrok-free.app/api/payments/payhere/notify" --project apps/api/src/FleetSync.Api`
   and restart the API. The ngrok address changes on every run unless it is reserved.
3. ngrok's inspector at `http://127.0.0.1:4040` shows each notify PayHere posts.

The notify cases in area 2 don't need ngrok: post the form from Postman straight to `http://localhost:5215`.

### Test cards (PayHere sandbox)

Any card holder name, any CVV and any future expiry date.

| Result | Visa | Mastercard | Amex |
| --- | --- | --- | --- |
| Success | 4916217501611292 | 5307732125531191 | 346781005510225 |
| Insufficient funds | 4024007194349121 | 5459051433777487 | 370787711978928 |
| Limit exceeded | 4929119799365646 | 5491182243178283 | 340701811823469 |
| Do not honor | 4929768900837248 | 5388172137367973 | 374664175202812 |
| Network error | 4024007120869333 | 5237980565185003 | 373433500205887 |

### Posting a notify from Postman

`POST http://localhost:5215/api/payments/payhere/notify`, no token, body **x-www-form-urlencoded**:

| Key | Value |
| --- | --- |
| `merchant_id` | `{{payhereMerchantId}}` |
| `order_id` | `{{paymentNumber}}` (the `PAY-…` number from checkout) |
| `payment_id` | any number, e.g. `320025071278`; a new one per payment |
| `payhere_amount` | `{{amount}}`: the checkout's `checkout.amount` text exactly, e.g. `27660.00` |
| `payhere_currency` | `LKR` |
| `status_code` | `{{statusCode}}`: `2` success, `0` pending, `-1` cancelled, `-2` failed, `-3` charged back |
| `md5sig` | `{{md5sig}}` |
| `method` | `VISA` |
| `status_message` | e.g. `Successfully completed the payment.` or `Insufficient funds` |
| `card_no` | `************1292` |

Keep `payhereMerchantId` and `payhereMerchantSecret` in a **local** Postman environment (secret type for the secret),
never in a shared or exported collection. Pre-request script:

```js
// md5sig = UPPER(MD5(merchant_id + order_id + payhere_amount + payhere_currency + status_code + UPPER(MD5(merchant_secret))))
const id = pm.environment.get('payhereMerchantId');
const secret = pm.environment.get('payhereMerchantSecret');
const orderId = pm.environment.get('paymentNumber');
const amount = pm.environment.get('amount');            // exactly as sent in payhere_amount
const currency = 'LKR';
const status = pm.environment.get('statusCode');
const secretHash = CryptoJS.MD5(secret).toString().toUpperCase();
pm.environment.set('md5sig', CryptoJS.MD5(id + orderId + amount + currency + status + secretHash).toString().toUpperCase());
```

### Checking the database

Read-only queries on the local database, e.g.:

```sql
SELECT "PaymentNumber", "Status", "OrderRecorded", "PayHerePaymentId", "CompletedAt"
FROM payments."Payments" WHERE "OrderNumber" = 'ORD-…' ORDER BY "CreatedAt";

SELECT "ReceivedAt", "PayHereOrderId", "StatusCode", "SignatureValid", "Outcome", "Reason"
FROM payments."PaymentNotifications" ORDER BY "ReceivedAt" DESC LIMIT 5;
```

## 1. Start checkout

`POST /api/customer/orders/{orderNumber}/payments` (customer only, no body). 201 for a new attempt with `Location`
`/api/customer/payments/{paymentNumber}`; 200 when an open attempt is reused. Body: `paymentNumber`
(`PAY-<year>-<6 digits>`), `orderNumber`, `status` `pending`, `amount`, `currency` `LKR`, and `checkout` (the signed
PayHere payload in snake_case: `sandbox`, `merchant_id`, `return_url`, `cancel_url`, `notify_url`, `order_id`, `items`,
`amount`, `currency`, `hash`, `first_name`, `last_name`, `email`, `phone`, `address`, `city`, `country`, `custom_1`).

| ID | Title | Preconditions | Steps | Expected result | Type | Result |
| --- | --- | --- | --- | --- | --- | --- |
| CO1 | Start a checkout | An accepted order; PayHere configured | POST the checkout | 201; `Location` `/api/customer/payments/<paymentNumber>`; `status` `pending`; `amount` = the accepted quotation's total; `checkout.order_id` = `paymentNumber`; `checkout.amount` has two decimals and no separators (`27660.00`); `checkout.sandbox` `true`; `checkout.notify_url` = the configured notify URL | API | |
| CO2 | The payload is signed, the secret never leaves | Response of CO1 | Compute `UPPER(MD5(merchant_id + order_id + amount + currency + UPPER(MD5(secret))))` locally from `checkout`; search the response for the secret | `checkout.hash` equals the computed value; the merchant secret appears nowhere in the response | API | |
| CO3 | Billing details | Response of CO1 | Read `checkout` | `first_name`/`last_name`/`email`/`phone` are the signed-in customer's (phone falls back to the order's contact phone); `address`/`city` are the order's pickup; `country` `Sri Lanka`; `items` "Transport order <orderNumber>"; `custom_1` = the order number | API | |
| CO4 | Again within 15 minutes reuses the attempt | CO1 less than 15 minutes ago | POST the checkout again | 200 (not 201); the same `paymentNumber`; still one `payments."Payments"` row for the order | API | |
| CO5 | After 15 minutes a new attempt | CO1's attempt still pending, more than 15 minutes old (`Payments:PendingTimeoutMinutes`, default 15) | POST the checkout again | 201 with a **new** `paymentNumber`; the old attempt's `Status` is `Expired` in the database | API | |
| CO6 | Already paid | An order paid in PN1 | POST the checkout | 409 `payments.already_paid` | API | |
| CO7 | Not accepted yet | An order with a quotation the customer hasn't answered (`quoted`) | POST the checkout | 409 `payments.not_payable`; the body's `orderStatus` is `quoted` | API | |
| CO8 | Declined or cancelled | An order whose quotation was declined (and one that was cancelled) | POST the checkout for each | 409 `payments.not_payable` with `orderStatus` `declined` / `cancelled` | API | |
| CO9 | Accepted quotation past its validity (DI-47) | An order accepted with a quotation whose `validUntil` has now passed (send one valid for a few minutes, accept it, wait) | POST the checkout | 409 `payments.quotation_expired`; no attempt created | API | |
| CO10 | PayHere not configured | Remove `Payments:PayHere:MerchantId` and `MerchantSecret` from User Secrets; restart | Check the API log; POST the checkout for an accepted order | The API starts and logs one warning "Payments is disabled in Development: …" naming the settings (no values); checkout 503 `payments.gateway_unavailable`. Put the settings back afterwards | API | |
| CO11 | Another company's order, or an unknown one | Second customer's token | POST the checkout for the test customer's accepted order; then for `ORD-0000` | 404 `orders.not_found` for both (another company's order looks the same as a missing one) | API | |
| CO12 | Roles | — | Coordinator token; no token; a customer account without a company | 403; 401; 403 `orders.customer_profile_missing` | API | |

## 2. PayHere notify

`POST /api/payments/payhere/notify`, anonymous, form-encoded (see "Posting a notify from Postman"). Start each case
with a checkout (CO1) for a new accepted order to get a `paymentNumber`, and use its exact `checkout.amount`. Rate
limit: 60 calls a minute per IP (`Payments:NotifyPermitLimit`).

| ID | Title | Preconditions | Steps | Expected result | Type | Result |
| --- | --- | --- | --- | --- | --- | --- |
| PN1 | Success marks the order paid | A pending attempt | Post with `status_code` `2`, correct `md5sig` | 200, empty body. `GET /api/customer/payments/{paymentNumber}`: `status` `succeeded`, `method` `VISA`, `cardLast4` `1292`, `reference` = `payment_id`, `completedAt` set. The order: `paymentStatus` `paid` and one `payment-received` history entry. Database: `OrderRecorded` true; notification `Applied` | API | |
| PN2 | Failed status | A pending attempt | Post with `status_code` `-2`, `status_message` `Insufficient funds` | 200. Payment `failed`, `failureReason` "Insufficient funds"; the order's `paymentStatus` `payment-failed` with a `payment-failed` history entry; a new checkout now gives 201 (the customer can try again) | API | |
| PN3 | Cancelled at PayHere | A pending attempt | Post with `status_code` `-1` | 200. Payment `cancelled`, `failureReason` "You cancelled the payment."; the order is unchanged (still `awaiting-payment`) | API | |
| PN4 | Duplicate notify | PN1 done | Post the same form again (same `payment_id`) | 200; nothing changes; still one `payment-received` entry on the order; the new notification is `Duplicate` | API | |
| PN5 | Late failure after success | PN1 done | Post `status_code` `-2` with PN1's `payment_id` (re-signed) | 200; the payment stays `succeeded` (forward-only); notification `Ignored` | API | |
| PN6 | Wrong md5sig | A pending attempt | Post a success with `md5sig` = 32 × `A` (or one computed with a different secret) | 200; payment still `pending`, order still `awaiting-payment`; notification `Rejected`, `SignatureValid` false, `Reason` "The md5sig doesn't match."; a warning in the API log without the md5sig or secret | API | |
| PN7 | Signature for another status can't be replayed | A pending attempt | Compute `md5sig` for `status_code` `-2` but send `status_code` `2` | 200; nothing changes; `Rejected`, "The md5sig doesn't match." | API | |
| PN8 | Wrong amount, correctly signed | A pending attempt | Post a success with `payhere_amount` `1.00` and an `md5sig` computed for `1.00` | 200; nothing changes; notification `Rejected`, `SignatureValid` true, `Reason` "Amount or currency doesn't match the attempt." | API | |
| PN9 | Wrong currency | A pending attempt | Post with `payhere_currency` `USD` (re-signed) | 200; nothing changes; `Rejected`, amount-or-currency reason | API | |
| PN10 | Missing md5sig | — | Post the form without `md5sig` (also try without `order_id`, and with a JSON body) | 400, empty body; nothing recorded in `PaymentNotifications`; a warning "PayHere notify refused with 400: …" in the log | API | |
| PN11 | Unknown order_id | — | Post a correctly signed success for `PAY-2026-999999` | 200; notification with no `PaymentId`, `Rejected`, "No payment has this order_id." | API | |
| PN12 | Unknown merchant | — | Post with another `merchant_id`, signed with your secret | 200; `Rejected`, "The merchant_id isn't ours." | API | |
| PN13 | Success the order can no longer take | An accepted order: checkout (attempt A); make A older than 15 minutes (or wait), checkout again (attempt B); pay B with PN1 | Post a success for A (new `payment_id`) | 200. A is `succeeded` with `OrderRecorded` false; its notification `Reason` starts "Order not recorded"; the order still has one `payment-received` entry; the API log has a warning "Payment <A> succeeded but order <ORD-…> could not be marked paid (…). Follow up for a refund." with no card or secret details | API | |

## 3. Payment status

`GET /api/customer/payments/{paymentNumber}` (customer only). The result page reads this; it never trusts PayHere's
return URL. Body: `paymentNumber`, `orderNumber`, `status` (`pending`, `succeeded`, `failed`, `cancelled`, `expired`,
`charged-back`, `refunded`), `amount`, `currency`, `method`, `cardLast4`, `reference`, `failureReason`, `createdAt`,
`completedAt`, `quotationValidUntil`, `invoiceNumber`.

| ID | Title | Preconditions | Steps | Expected result | Type | Result |
| --- | --- | --- | --- | --- | --- | --- |
| PS1 | A pending attempt | CO1 | GET the payment | 200; `status` `pending`; `completedAt`, `cardLast4`, `reference` null; `quotationValidUntil` = the quotation's `validUntil` | API | |
| PS2 | A paid attempt | PN1 | GET the payment | 200; `status` `succeeded`; `cardLast4` `1292` (only the last four digits are stored); `invoiceNumber` null (invoices aren't built yet) | API | |
| PS3 | Same company, another user | A second account in the test customer's company | GET PN1's payment as that user | 200 (payments belong to the company) | API | |
| PS4 | Another company | Second customer's token | GET PN1's payment; then `PAY-2026-999999` | 404 `payments.not_found` for both | API | |
| PS5 | Roles | — | Coordinator token; no token | 403; 401 | API | |

## 4. Payment history and KPIs

`GET /api/customer/payments?status=&period=&page=&pageSize=` (customer only). `status`: `all` (default), `paid`,
`failed`, `refunded`; `period`: `last-3-months` (default), `last-6-months`, `this-year`; `pageSize` default 20, max 100.
Lists only paid, failed and refunded attempts (never pending, cancelled or expired), newest first. KPIs cover all the
company's payments whatever the filters, by `completedAt` in the **Sri Lankan** month and year.

| ID | Title | Preconditions | Steps | Expected result | Type | Result |
| --- | --- | --- | --- | --- | --- | --- |
| PH1 | New company: empty | Second customer with no payments | GET the history | 200; `items` empty; `totalCount` 0; KPIs zero; `kpis.lastPayment` null | API | |
| PH2 | What is listed | The test customer after PN1–PN3 and an open CO1 attempt | GET the history | Paid and failed attempts listed; the pending and the cancelled attempts are not; each row has `orderNumber`, `pickupCity`, `destinationCity`, `amount`, `status` (`paid`/`failed`), `reference`, `failureReason`; `invoiceNumber` null | API | |
| PH3 | Status filter | As PH2 | `?status=paid`, then `?status=failed` | Only paid rows, then only failed rows; KPIs identical in both answers | API | |
| PH4 | Period filter | As PH2 | `?period=this-year`, `?period=last-6-months` | Rows created since 1 Jan (Sri Lankan time) / since six months ago; default is the last 3 months | API | |
| PH5 | Paging | More than 2 listed payments | `?pageSize=2&page=1`, then `page=2` | 2 rows each, no row twice, newest first; `totalCount` the same on both; `page` and `pageSize` echoed | API | |
| PH6 | KPIs | As PH2 | Read `kpis` | `paidThisMonth` = sum and count of payments succeeded this Sri Lankan month; `lastPayment` = the newest paid one (`amount`, `orderNumber`, `paidAt`); `failedThisMonth` = failed attempts this month; `paidThisYear` = sum and number of **distinct** orders paid this year | API | |
| PH7 | Bad query | — | `?pageSize=500`; `?status=pending`; `?period=last-30-days` | 400 `validation_failed` for each | API | |
| PH8 | Company scoping and roles | Both customers have payments | GET as each; coordinator token; no token | Each sees only their company's rows and KPIs; 403; 401 | API | |

## 5. Web flow (PayHere sandbox)

Needs `feat/KAN-268-web-payments`, PayHere configured with a sandbox merchant, and the ngrok notify URL (see
"Test setup"). Pages: Payment `/customer/quotations/{orderNumber}/pay`, result `/customer/payments/{paymentNumber}`
(PayHere's return URL), history `/customer/payments`. Dates are shown in Sri Lankan time, amounts as LKR.

| ID | Title | Preconditions | Steps | Expected result | Type | Result |
| --- | --- | --- | --- | --- | --- | --- |
| PW1 | Accept and pay opens the Payment page | Signed in as the customer; an awaiting quotation | On the Fare quotation page press **Accept and pay** | Goes to `/customer/quotations/<orderNumber>/pay` (not Order details); the Payment summary shows the order, route, pickup (e.g. "Tue, 29 Dec, 08:00"), fare quotation and total | Web | |
| PW2 | Pay now from Order details and Go to payment | An accepted, unpaid order | Press **Pay now** on Order details; press **Go to payment** on the Fare quotation page | Both open the same Payment page for that order | Web | |
| PW3 | PayHere's script only on this page | DevTools → Network | Open My orders, then the Payment page | `payhere.js` from `www.payhere.lk` loads only on the Payment page | Web | |
| PW4 | Successful payment | An accepted order | **Pay LKR …**; in PayHere's window pay with the Success card | The button shows "Waiting for PayHere…"; after PayHere closes, the result page shows "Confirming your payment…", then **Payment successful** with amount, "Paid with Card ending 1292", the reference and date; **View order** opens the order, now paid; no "Download invoice" button (no invoices yet). ngrok's inspector shows PayHere's notify | Web | |
| PW5 | Failed payment | An accepted order | Pay with the Insufficient funds card | Result page **Payment failed**: "The payment didn't go through, so no money was taken. …", "Your quotation is still valid until <date>", the reason; **Try again** reopens the Payment page and paying with the Success card works | Web | |
| PW6 | Window closed | An accepted order | **Pay**, then close PayHere's window without paying | Stays on the Payment page with "Payment window closed": no money taken; pressing **Pay** again within 15 minutes reuses the same attempt (CO4) | Web | |
| PW7 | Already paid | The order paid in PW4 | Open its Payment page | Banner "This order can't be paid now": "<order> is already paid. There is nothing more to pay." and **View order**; no Pay button | Web | |
| PW8 | Not payable / expired | An order not yet accepted; an accepted order past its validity | Open each Payment page | "This order can't be paid now" with "Accept the quotation for <order> first. …" / "The quotation for <order> expired on <date>. The coordinator will send you a new one." and **View quotation** | Web | |
| PW9 | Payments unavailable | PayHere settings removed (CO10) | Open an accepted order's Payment page; press **Pay** | Banner "Online payment isn't available": "Online payment isn't available right now. No money was taken. Please try again later." PayHere doesn't open | Web | |
| PW10 | Result page polls and then says "still processing" | Start a checkout and open `/customer/payments/<paymentNumber>` without paying (or with the notify URL unreachable) | Watch the page for a minute (DevTools → Network) | "Confirming your payment…" while it asks the API every 2 seconds; after about a minute (30 tries) **Your payment is still processing**, "Don't pay again…", with **Check again** and **View order**; **Check again** starts polling again; posting a success notify (PN1) then shows **Payment successful** | Web | |
| PW11 | Never trusts the return URL | — | Open `/customer/payments/PAY-2026-999999`; open another company's payment number | "Payment not found" for both; nothing is marked paid | Web | |
| PW12 | Payment history page | After PW4 and PW5 | Open **Payments** | KPI cards (Paid in <month>, Last payment, Failed attempts, Paid this year) agree with PH6; rows show date and time, order, "Pickup → Destination" or the failure reason, amount and reference, Paid/Failed badge; no Invoice buttons; the invoice card says "Invoices aren't available yet"; Status and Period filters and Previous/Next (6 per page) change the rows and the URL; the subtitle reads "your company's orders" | Web | |

## Findings

Record failures here: the case ID, what happened, the request and response (no tokens, merchant secrets, `md5sig`
values or card numbers), and the fix or issue raised.

| Case | What happened | Follow-up |
| --- | --- | --- |
| | | |
