# 01 — Reference analysis: Rest POS v3.2.2

This document records what the legacy product does, what it structurally is, and how DineFlow AI maps to it. It exists so that reviewers can see the functional benchmark without needing the vendor package.

> **Scope note.** `old code/` in this repository contains the vendor's Rest POS v3.2.2 package (537 files, ~26.8 MB) and is used **only** as a behavioural reference. The legacy solution is not referenced by `DineFlow.sln`, is not compiled, and no source, database script, image, theme or trademark from it is copied into DineFlow AI. `old code/` is excluded from the shipped repository.

## 1. What the legacy product is

| Aspect | Rest POS v3.2.2 |
| --- | --- |
| Client | WPF desktop application (C# / XAML), single `RestPOS.csproj`, .NET Framework era |
| Backend | MySQL database, provisioned manually through phpMyAdmin |
| Install model | Per-terminal install, splash screen → login → home shell |
| Licensing | Activation-key model (`Activation_instructions.docx`, `Upgrade_Res`) |
| Documentation | `Resto_POS_Documnetation.docx`, `Language_translation_Resource_Developers_guideLine.docx`, `Change_logs.txt` |
| Localisation | Resource-file based multi-language support |

### Module folders in the legacy client

| Folder | Files | Responsibility |
| --- | --- | --- |
| `Sales_Register` | 14 | The till: order entry, hold/recall, payment, returns |
| `Items` | 12 | Menu items, categories, sauce/modifier options |
| `Reports` | 10 | Sales, item, payment, credit and expense reporting |
| `Notifications` | 8 | Alerts and message surfaces |
| `Settings` | 6 | Store configuration, terminals, printing |
| `User_mgt` | 4 | Users, roles, work records |
| `Customer` | 2 | Customer master and credit balances |
| `Help`, `Resource`, `Themes` | — | Help content, images, skinning |

### Database surface observed in `restpos.sql`

| Legacy table / view | Meaning |
| --- | --- |
| `tbl_category` | Menu categories |
| `tbl_saleinfo` | Order header |
| `sales_item` | Order lines |
| `sales_payment` | Tenders against an order |
| `tbl_sauceoptions` | Modifiers / add-ons (called "sauces" in that market) |
| `tbl_hold_sales_item` | Parked ("held") tickets |
| `return_item` | Returns / refunds |
| `tbl_tablezone` | Zones and tables |
| `tbl_terminallocation` | Terminal → printer / station routing |
| `tbl_tokenno` | Daily token (order number) sequence |
| `tbl_customer`, `tbl_custcredit`, `customercredit`, `tbl_duepayment` | Customer accounts and receivables |
| `purchase` | Purchasing |
| `tbl_expense` | Expense capture |
| `usermgt` | Users |
| `tbl_workrecords`, `vw_workrecords` | Shifts / attendance |
| `storeconfig` | Store-level settings |
| `vw_receiptitembind`, `vw_tablezonedatabind` | Receipt and floor binding views |

## 2. Functional inventory of the legacy product

What the original does, at the level of behaviour rather than code:

1. **Till operation** — browse by category, build a ticket, attach sauce/modifier options, park and recall tickets, take payment (cash / card / credit), issue a receipt, process returns.
2. **Order numbering** — daily token sequence per terminal.
3. **Floor** — zone and table master, table assignment.
4. **Customers** — master record, credit balance, receivable tracking, due payment capture.
5. **Items** — category and item master with option groups.
6. **Users** — user master, role assignment, work records (shift log).
7. **Reports** — sales by period, by item, by payment type, returns, expenses, credit.
8. **Settings** — store configuration, terminal and printer layout.
9. **Notifications** — operational alerts.
10. **Extras** — multi-language resources, theme/skin support, activation-based licensing.

## 3. Gaps in the legacy product that DineFlow AI closes

The reference product is a solid counter till but stops short of a modern restaurant platform. These are the deliberate design choices in DineFlow AI:

| Legacy gap | DineFlow AI answer |
| --- | --- |
| No kitchen display — paper tickets only | Dedicated `DineFlow.KitchenDisplay` with station routing, per-dish state machine, late escalation |
| No recipe-level inventory — purchasing is a separate ledger | Recipe-driven automatic stock deduction at settlement, with a stock-movement ledger and below-par alerting |
| MySQL only, provisioned by hand via phpMyAdmin | Provider-agnostic EF Core: zero-config SQLite by default, PostgreSQL one setting away |
| Monolithic client, no integration surface | Minimal HTTP API over the same service layer, JWT + permission gates, usable by terminals, integrations and tests |
| No auditability of sensitive actions | `AuditLog` entity, permission constants for void / discount / approval / reprint |
| Nothing analytical beyond reporting | AI copilot, menu engineering, forecasting, anomaly detection, invoice parsing |
| No offline/degraded mode | AI layer degrades to a deterministic offline model; the till never blocks on the network |
| Per-terminal database coupling | Tenant → branch → zone hierarchy, offline sync queue entity for eventual reconciliation |
| Activation-key lock-in | MIT licensed, no activation |

## 4. Mapping: legacy concept → DineFlow AI

| Legacy | DineFlow AI | Notes |
| --- | --- | --- |
| `tbl_saleinfo` | `Order` | Adds `OrderStatus`, `KitchenStatus` per line, discount and approval fields |
| `sales_item` | `OrderLine` | Adds modifier collection and kitchen timestamps (`QueuedUtc`, `StartedUtc`, `ReadyUtc`) |
| `sales_payment` | `Payment` | Adds tender/change and payment status |
| `tbl_sauceoptions` | `ModifierGroup` / `ModifierOption` / `MenuItemModifierGroup` | Normalised instead of a flat option list |
| `tbl_category` | `Category` | — |
| *(item master inside `tbl_category` scope)* | `MenuItem`, `MenuItemVariant`, `RecipeLine` | Adds variants and recipe composition |
| `tbl_hold_sales_item` | `Order` with `OrderStatus = Open` | Held state is a status, not a separate table |
| `return_item` | `PosVoidOrder` / `PosRefund` permissions on `OrderLine` void | Void with reason, audit logged |
| `tbl_tablezone` | `Zone` + `RestaurantTable` | Adds occupancy state and party size |
| `tbl_tokenno` | Order number generator (`yyyyMMdd-####`) | Human-readable ticket numbers |
| `usermgt` | `Employee` + `EmployeeRole` + permission constants | Granular permissions rather than coarse roles |
| `tbl_workrecords` | `Shift` | Shift log with open/close |
| `storeconfig` | `BranchSetting`, `Tenant`, `Branch` | Multi-tenant, multi-branch |
| `tbl_expense` | Not re-implemented in 1.0 | See roadmap |
| `purchase` | `Supplier`, `PurchaseOrder`, `PurchaseOrderLine` | Proper receiving flow |
| — | `Ingredient`, `StockMovement`, `OrderStockDeduction` | New: real inventory with ledger |
| — | `Customer`, `LoyaltyTransaction`, `CustomerFeedback`, `LoyaltyTier` | New: loyalty and feedback |
| — | `CashSession`, `CashSessionStatus` | New: cash drawer reconciliation |
| — | `AuditLog`, `SystemAlert`, `AiInteractionLog`, `SyncQueueEntry` | New: auditability, alerting, AI traceability, offline sync |

## 5. What was intentionally not carried over

- **Activation / licensing subsystem** — replaced by MIT licensing; a commercial build does not need a key server.
- **Theme and skin engine** — a single coherent dark operator theme instead; theming was a 2010s requirement.
- **Resource-file localisation** — 1.0 is English-only; the copy layer is isolated so localisation can be reintroduced without touching business logic.
- **Expense capture** — deliberately deferred; it needs an approval workflow that belongs with purchasing, which is already modelled.
- **The exact database schema** — re-derived from behaviour, normalised, and extended. No view, table or column definition was copied.

## 6. How the study was used

1. Read `README.txt`, `Change_logs.txt` and the two `.docx` documents to establish the product's own description of scope.
2. Enumerated the module folders to derive the real feature set (folders are a more honest map than marketing copy).
3. Read `restpos.sql` to understand the data model's intent — what a sale, a payment, a held ticket and a customer credit *are* in this domain.
4. Rebuilt the domain from first principles in `DineFlow.Domain`, then designed the kitchen, inventory and AI layers that the legacy product never had.
5. Verified the result by running it: a ticket was created, fired to the kitchen, prepared and bumped, paid in cash with change, and receipted end to end — evidence in [06-testing-and-validation.md](06-testing-and-validation.md).
