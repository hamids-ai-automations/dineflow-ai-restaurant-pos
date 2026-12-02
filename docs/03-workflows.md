# 03 — Operational workflows

Every workflow below is implemented in `DineFlow.Application` and is reachable from all three hosts. Where a step writes to the database, the field that records it is named.

## 1. Order lifecycle

```
Draft ──add lines──▶ Open ──send to kitchen──▶ SentToKitchen ──all dishes served──▶ Served
  │                    │                                                            │
  │                    ├──void ticket────────────────────────▶ Voided               │
  │                    └──payment + complete────────────────────────────────▶ Completed
  │                                                                                 │
  └──────────────────────────── refund─────────────────────────────────────▶ Refunded
```

| Stage | Trigger | Persistence |
| --- | --- | --- |
| Create | `New ticket` in the POS, or `POST /api/orders` | `Order` row, number `yyyyMMdd-####` (per-branch daily sequence), `Status = Open`, `OpenedUtc` |
| Add line | Menu item tap | `OrderLine` with quantity, unit price, tax snapshot, optional modifiers, optional note; `KitchenStatus = NotSent` |
| Discount | `Discount` button, or `POST /api/orders/{id}/discount` | `DiscountType` (percent / fixed), `DiscountValue`, `DiscountReason`; discounts above the approval threshold require `PosApproveLargeDiscount` and are written to `AuditLog` |
| Void line | Line `×` with reason | Line removed, reason and actor recorded in `AuditLog` |
| Fire | `Send to kitchen`, or `POST .../send-to-kitchen` | `Status = SentToKitchen`, `SentToKitchenUtc`; each line `KitchenStatus = Queued` + `QueuedUtc` |
| Serve | Kitchen `Bump` on every line | Line `KitchenStatus = Served`; when all lines are served the order advances to `Served` |
| Settle | `Take payment` → `Confirm payment`, or `POST .../payments` then `.../complete` | `Payment` row, `PaidTotal`, `ChangeGiven`, `ClosedUtc`, `Status = Completed` |

### Numbering

`OrderNumber` is human-readable and sequence-based (`20261202-0022`, `20261202-0023`), generated inside the same unit of work that inserts the order, so a failed insert cannot burn a number.

### Why "Send to kitchen" had to be fixed

`SendToKitchenCommand` was constructed as `new AsyncRelayCommand(SendToKitchenAsync, () => OrderId.HasValue)`. `OrderId`'s setter raised `PropertyChanged` for itself and `HasOrder`, but never re-queried `CanExecute`, so a ticket loaded from the database left the button permanently disabled even though the order existed. The setter now calls `(SendToKitchenCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged()`. Verified by reloading ticket `20261202-0022` and firing `20261202-0023` end to end.

## 2. Kitchen workflow

```
NotSent ──fire──▶ Queued ──Start──▶ Preparing ──Ready──▶ Ready ──Bump──▶ Served
                                                              └──Recall──▶ Ready
```

| Action | Permission | Effect |
| --- | --- | --- |
| View board | `KitchenView` | Station queue with elapsed time since `QueuedUtc` |
| `Start` | `KitchenUpdateStatus` | `KitchenStatus = Preparing`, `StartedUtc` stamped |
| `Ready` | `KitchenUpdateStatus` | `KitchenStatus = Ready`, `ReadyUtc` stamped |
| `Bump` | `KitchenUpdateStatus` | `Served`; ticket disappears from the active queue |
| `Recall` | `KitchenUpdateStatus` | Returns a bumped dish to `Ready` |

- **Station routing**: a line's dish belongs to the station defined by its menu item (Fryer, Grill, Cold, Bar). A display signed into `Grill` sees only grill dishes — the same ticket can appear on two screens, one card per station.
- **Late escalation**: derived from `QueuedUtc` against a per-station target time, rendered as `LATE`. Because it is computed from stored timestamps, restarting the display does not reset the clock.
- **Card granularity**: the board renders one leaf card per dish. Parent `DataItem`s aggregate several cards, so automation must address the leaf (verified during validation).

## 3. Payment workflow

1. `Take payment` opens the tender dialog with `Amount due` pre-filled from the ticket total.
2. Method selection: `Cash`, `Card`, `DigitalWallet`, `BankTransfer`, `StoreCredit` (`PaymentMethod`).
3. For cash, `Cash tendered` must be ≥ amount due; `Change due` is computed live.
4. `Confirm payment` writes a `Payment` row (`Status = Completed`, `Tendered`, `Change`), updates the order's `PaidTotal`, and moves the order to `Completed` with `ClosedUtc`.
5. Under-tender is rejected with a validation message; over-tender beyond the cash rounding policy is accepted and change is recorded.

Observed reference run: ticket `20261202-0023`, total `Rs 2,482.40`, cash tendered `Rs 2,500.00`, change `Rs 17.60`, UI confirmation `Ticket settled — change Rs 18`.

## 4. Receipt workflow

`ReceiptService` builds a `ReceiptDocument` (branch header, order metadata, lines with modifiers, subtotal, discount, tax, total, tender, change, footer) and renders it to two targets:

| Target | Format | Consumer |
| --- | --- | --- |
| Preview / print | Plain text | Notepad preview, A4 or 80 mm text printer |
| Thermal | ESC/POS byte sequence | 58/80 mm receipt printer via `PRINT` verb or raw port |

Layout rules: money right-aligned in a fixed column, quantities prefixed `x`, tax lines only when a `TaxRate` applies, footer carries the operator brand line. The endpoint is `GET /api/orders/{id}/receipt` and requires `PosReprintReceipt`.

Reference run: `Print receipt` produced a Notepad document `receipt-20261202-0023` containing subtotal `Rs 2,140.00`, GST `Rs 342.40`, total `Rs 2,482.40`, cash `Rs 2,500.00`, change `Rs 17.60`, footer `Powered by DineFlow AI`. The API variant returned `200` with a 921-character ESC/POS payload; an unknown order id returns `404`.

## 5. Inventory workflow

```
Purchase order ──receive──▶ Stock in (movement: Purchase)
Sale settled ──recipe──▶ Stock out (movement: Consumption, OrderStockDeduction)
Adjustment ──▶ StockMovement (Adjustment / Waste / Transfer)
```

- **Recipe-driven deduction**: settling an order walks each line's `MenuItem` → `RecipeLine` → `Ingredient`, deducts `quantity × recipe quantity`, and records an `OrderStockDeduction` so a refund can reverse it deterministically.
- **Ledger, not a counter**: `Ingredient.CurrentStock` is a cached projection; `StockMovement` is the audit trail with type, delta, reason, actor and timestamp.
- **Below par**: an ingredient is "low" when `CurrentStock <= ParLevel`. Surfaced in the Inventory view, `GET /api/inventory/low-stock`, and the copilot briefing.
- **Adjustments** require `InventoryAdjust` and always write a movement row with a reason.

Reference run: adjusting `Pizza Dough` and `Beef Mince` through `POST /api/inventory/{id}/adjust` moved stock and produced matching `StockMovement` rows.

## 6. Shift and cash session workflow

- `Shift` opens on sign-in for a cashier and closes on sign-out, giving per-employee trading windows.
- `CashSession` records opening float, cash sales, payouts and counted close, with `CashSessionStatus = Open / Closed`. Variance between expected and counted cash is the reconciliation figure.
- Both require their respective permissions (`EmployeeManage`, `CashSessionManage`) for anything beyond the operator's own session.

## 7. Reporting workflow

`AnalyticsService` computes, per branch and date window:

| Metric | Definition |
| --- | --- |
| Revenue | Sum of `GrandTotal` for `Completed` orders in the window |
| Orders | Count of completed orders |
| Average bill | Revenue ÷ orders |
| Gross margin | (Revenue − food cost from recipe quantities) ÷ revenue |
| Category mix | Revenue grouped by category |
| Trading curve | Revenue bucketed by hour of `ClosedUtc` local time |
| Discounts / voids | Amount and count, with reasons |

Reference run of the Reports view: revenue `Rs 22,550`, 11 orders, gross margin `70.6%`. The copilot briefing read a wider window (`Rs 31,366`, average bill `Rs 2,413`, 3 tables occupied) — the two surfaces intentionally accept different date scopes.

## 8. Offline and degraded operation

- The desktop and kitchen hosts talk to a local SQLite file: no network dependency for trading.
- `SyncQueueEntry` models outbound changes for a future cloud/branch sync; entries carry `SyncStatus` (`Pending → InFlight → Succeeded / Failed / Conflict`).
- The AI layer degrades to `OfflineLanguageModel` when no API key is configured; the till never waits on a model.
- A failed remote model call surfaces as a normal copilot answer (from the offline path), not as an exception in the till.

## 9. Audit

`AuditLog` records actor, action, entity, entity id, before/after payload and UTC timestamp for: void line, void ticket, discount application, large-discount approval, permission changes, manual stock adjustment, cash session close, receipt reprint. Permission failures are not written to the audit log (they are a non-event) but are counted by the API's authorisation handler.
