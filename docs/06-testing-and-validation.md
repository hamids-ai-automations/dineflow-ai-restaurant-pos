# 06 — Testing and validation log

Two kinds of evidence are recorded here: the automated suite, and a dated manual end-to-end run against a live database. Nothing in this document is projected or estimated — every number was observed.

Build/validation date: **2 December 2026** · machine: Windows 10 build 19045 · .NET 8 · SQLite · seeded branch `LHR-01`.

## 1. Automated suite

```
dotnet test DineFlow.sln -c Debug --nologo -v q
Passed! - Failed: 0, Passed: 27, Skipped: 0, Total: 27, Duration: 14s
```

| Test file | Focus | Notable assertions |
| --- | --- | --- |
| `PricingCalculatorTests.cs` | Money and tax maths | line totals with modifiers; percentage and fixed discount; tax applied to discounted subtotal; rounding stability across quantities |
| `OrderWorkflowTests.cs` | Order state machine | `Open → SentToKitchen → Completed` transitions; line void leaves totals consistent; firing stamps `QueuedUtc` on every line |
| `PermissionsTests.cs` | Authorisation matrix | each role's permission set; cashier cannot approve its own large discount; kitchen role can only advance status |
| `ReceiptDocumentTests.cs` | Receipt rendering | header/branch data present; totals reconcile with the order; ESC/POS output non-empty and line-terminated; unknown order produces no document |

Build after the final fix: `Build succeeded. 0 Warning(s), 0 Error(s)`.

## 2. API smoke run

Executed against `http://localhost:5080` with a real JWT.

| Step | Result |
| --- | --- |
| `POST /api/auth/login` (`admin`) | `200`, token issued |
| `GET /api/menu` | `200`, 6 categories with items, variants and modifier groups |
| `POST /api/orders` | `200`, order number issued |
| `POST /api/orders/{id}/lines` | `200`, line + modifiers persisted |
| `POST /api/orders/{id}/send-to-kitchen` | `204`, all lines `Queued` |
| `POST /api/orders/{id}/payments` | `200`, tender recorded |
| `POST /api/orders/{id}/complete` | `200`, order `Completed` |
| `GET /api/reports/dashboard` | `200`, KPIs computed |
| `GET /api/inventory/low-stock` | `200` |
| `POST /api/inventory/{id}/adjust` | `200`, stock moved, `StockMovement` written |
| `GET /api/copilot/briefing` | `200` |
| `POST /api/copilot/ask` | `200` |
| `GET /api/orders/{id}/receipt` | `200`, 921-character ESC/POS payload |
| `GET /api/orders/{random-guid}/receipt` | `404` |

Inventory adjustment probe: `Pizza Dough` and `Beef Mince` moved by the requested delta, with matching `StockMovement` rows (type and reason recorded).

## 3. End-to-end desktop run (live, ordered, fired, cooked, paid, receipted)

This is the run that proves the three hosts agree.

### 3.1 Bug found and fixed during validation

| Aspect | Detail |
| --- | --- |
| Symptom | `Send to kitchen` was greyed out on a ticket that already existed (`20261202-0022`), so the ticket could not be fired from the UI |
| Diagnosis | `SendToKitchenCommand = new AsyncRelayCommand(SendToKitchenAsync, () => OrderId.HasValue)`; the `OrderId` setter raised `PropertyChanged` but never re-evaluated `CanExecute`, so the button kept whatever state it had at construction |
| Fix | `OrderId` setter now calls `(SendToKitchenCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged()` |
| Rebuild | `dotnet build DineFlow.sln -c Debug` → 0 warnings, 0 errors |
| Confirmation | After reload, the button reported `enabled=True` and invoked successfully |

A second, unrelated observation from the same run: the UI Automation tree exposes coordinate rectangles in a DPI-scaled space that does not match raw screen pixels, so the reliable automation path is UI Automation patterns (`InvokePattern`, `ValuePattern`, `SelectionItemPattern`) and never mouse coordinates.

### 3.2 Ticket `20261202-0023` — created in the UI

| Step | Observed |
| --- | --- |
| Create | `New ticket` → order `20261202-0023`, `Status = Open` |
| Lines | `Beef Burger` ×1, `Chicken Wings` ×1 added from the menu grid |
| Totals | subtotal `Rs 2,140.00`, GST `Rs 342.40`, total `Rs 2,482.40` |
| Fire | `Send to kitchen` enabled → invoked → `Status = SentToKitchen`, `SentToKitchenUtc = 2026-12-02 13:23:31`, both lines `Queued` with `QueuedUtc` stamped |

### 3.3 Kitchen display

| Step | Observed |
| --- | --- |
| Station sign-in | `admin` via UI Automation `ValuePattern`; window title changed to `DineFlow Kitchen Display — 18:25:43` |
| New ticket arrived | `20261202-0023` visible on the **Grill** station as `1x Beef Burger`, `Queued` (board summary at that moment: 14 dishes — 9 Fryer, 5 Grill) |
| `Start` on `Chicken Wings` | DB: `KitchenStatus = Preparing`, `StartedUtc = 2026-12-02 13:37:40` |
| `Ready` on `Beef Burger` | DB: `KitchenStatus = Ready`, `ReadyUtc = 2026-12-02 13:38:38`; `Chicken Wings` remained `Preparing` (per-dish independence confirmed) |

Both actions required `kitchen.status.update`, which the `admin` role holds. Card-level automation had to target the leaf `DataItem` — invoking a parent container's button reports success but changes nothing, because the parent aggregates several tickets.

### 3.4 Payment

| Step | Observed |
| --- | --- |
| `Take payment` | Dialog: amount due `Rs 2,482.40`, method, amount to charge, cash tendered, reference, change due |
| Tender | cash `Rs 2,500.00` |
| `Confirm payment` | `Status = Completed`, `PaidTotal = 2,482.40`, `ChangeGiven = 17.60`, `ClosedUtc = 2026-12-02 13:41:42` |
| Payment row | `Cash`, amount `2,482.40`, tendered `2,500.00`, change `17.60`, `Status = Completed` |
| UI | `Ticket settled — change Rs 18` |

### 3.5 Receipt

`Print receipt` opened `receipt-20261202-0023` containing:

```
DineFlow Lahore                       (branch header)
Beef Burger ... Chicken Wings ...
Subtotal        Rs 2,140.00
GST             Rs   342.40
Total           Rs 2,482.40
Cash            Rs 2,500.00
Change          Rs    17.60
Powered by DineFlow AI                (footer)
```

Totals reconcile exactly with the order row and the payment row.

### 3.6 Cross-host consistency check

Order `20261202-0022` was fired by API (`POST /api/orders/{id}/send-to-kitchen` → `204`) while the desktop UI for the same ticket had shown lines as `NotSent`. Querying SQLite showed `Status = SentToKitchen` with `SentToKitchenUtc = 2026-12-02 12:52:04` and every line `Queued`. The divergence was the stale command state behind the disabled button (§3.1), not disagreement between hosts — after the fix, the same ticket's lines and states render correctly in both.

## 4. Screenshot evidence

All captured from the running build; files live in [`docs/screenshots/`](screenshots/).

| File | View | Data visible |
| --- | --- | --- |
| `01-login.png` | Sign-in window | operator login form |
| `02-pos-ticket.png` | Point of sale | ticket `20261202-0022`, 3 lines, `Rs 3,990.40` |
| `03-pos-payment.png` | Payment dialog | amount due `Rs 2,482.40`, cash tendered, change due |
| `04-pos-receipt.png` | Receipt preview | full receipt with totals, cash, change |
| `05-kitchen-display.png` | Kitchen board | Fryer/Grill stations, multiple tickets, `LATE` escalation |
| `06-inventory.png` | Inventory | 16 ingredients, 0 below par, stock value `Rs 867` |
| `07-reports.png` | Reports | revenue `Rs 22,550`, 11 orders, gross margin `70.6%` |
| `08-ai-copilot.png` | AI copilot | sales `Rs 31,366`, average bill `Rs 2,413`, 3 tables occupied |
| `09-floor-tables.png` | Floor & tables | 12 tables, 3 occupied, 9 available |

## 5. What is not covered by automated tests

Stated plainly, because a missing test is a risk you should know about:

| Area | Status |
| --- | --- |
| WPF view-model commands | Verified manually (§3), no automated UI tests |
| Kitchen display rendering | Verified manually; the board is driven by the same service calls that are unit-tested |
| Receipt printing to a physical ESC/POS device | Payload verified as text; no hardware in the test environment |
| PostgreSQL provider | Configured and referenced, not exercised in this run — SQLite was the validation target |
| Concurrency (two tills on one ticket) | Not tested; the single-file SQLite model assumes one writer at a time per terminal |
| Load / performance | Not benchmarked; seeded dataset is a demo restaurant, not production volume |
| Security | Permission logic unit-tested; no penetration test performed |

## 6. How to reproduce

```powershell
dotnet build DineFlow.sln -c Debug
dotnet test  DineFlow.sln -c Debug

# desktop + kitchen, two windows
dotnet run --project src\DineFlow.Desktop
dotnet run --project src\DineFlow.KitchenDisplay

# API smoke
$env:ASPNETCORE_URLS = "http://localhost:5080"
$env:DINEFLOW_JWT_KEY = "<32+ byte secret>"
dotnet run --project src\DineFlow.Api
```

Then in the till: `New ticket` → add two items → `Send to kitchen` → on the kitchen board `Start` then `Ready` → back at the till `Take payment`, cash above the total → `Confirm payment` → `Print receipt`.
