# DineFlow AI — Intelligent Restaurant POS & Management System

A complete, offline-first restaurant platform for .NET 8: a touch POS for the counter, a live kitchen display for the line, a manager console for inventory / reports / floor, and an AI copilot that reads your own trading data and explains what to do next.

Built from scratch as an independent re-imagining of the classic **Rest POS v3.2.2** desktop product — same operational coverage, none of the proprietary code, brand assets or licensing of the original.

<p align="center">
  <img src="docs/screenshots/02-pos-ticket.png" alt="DineFlow AI point of sale" width="900">
</p>

---

## Table of contents

- [What it does](#what-it-does)
- [Screens](#screens)
- [Architecture](#architecture)
- [Quick start](#quick-start)
- [Default credentials](#default-credentials)
- [Where data lives](#where-data-lives)
- [Project layout](#project-layout)
- [HTTP API](#http-api)
- [Permissions](#permissions)
- [Testing](#testing)
- [Documentation](#documentation)
- [Roadmap](#roadmap)
- [License & attribution](#license--attribution)

---

## What it does

| Area | Capability |
| --- | --- |
| **Point of sale** | Category/menu browse, ticket building, line modifiers, per-line notes, discounts (with large-discount approval), void with reason, cash / card / wallet payment, change calculation, receipt preview and print |
| **Kitchen display** | Station-filtered board (Fryer, Grill, Cold, Bar), per-dish state machine `Queued → Preparing → Ready → Served`, late-ticket escalation by elapsed time, bump / recall |
| **Floor & tables** | 12-table floor plan across zones, table status (Available / Occupied / Reserved / Dirty), party size, table-to-ticket linkage |
| **Inventory** | 16 ingredients with par levels, stock movements ledger, purchase orders and receiving, low-stock alerts, recipe-driven automatic deduction on settlement |
| **Reports** | Revenue, order count, average bill, gross margin, category mix, hourly trading curve, discount and void tracking |
| **AI copilot** | Natural-language Q&A over live trading data, shift briefing, menu-engineering (stars / plough-horses / puzzles / dogs), sales forecasting, anomaly detection, invoice parsing, marketing copy generation |
| **Platform** | Tenant / branch / zone model, employees and roles, shifts, cash sessions, audit log, offline sync queue, system alerts |

The POS never depends on the AI layer to take an order. If no API key is configured, the copilot falls back to a deterministic offline model and the till keeps trading.

## Screens

| POS ticket | Payment |
| --- | --- |
| ![POS](docs/screenshots/02-pos-ticket.png) | ![Payment](docs/screenshots/03-pos-payment.png) |

| Kitchen display | Receipt |
| --- | --- |
| ![KDS](docs/screenshots/05-kitchen-display.png) | ![Receipt](docs/screenshots/04-pos-receipt.png) |

| Inventory | Reports |
| --- | --- |
| ![Inventory](docs/screenshots/06-inventory.png) | ![Reports](docs/screenshots/07-reports.png) |

| AI copilot | Floor & tables |
| --- | --- |
| ![Copilot](docs/screenshots/08-ai-copilot.png) | ![Floor](docs/screenshots/09-floor-tables.png) |

All screenshots were captured from a live run of the build in this repository, trading against a real SQLite database — not mock-ups.

## Architecture

```
┌────────────────────┐  ┌────────────────────┐  ┌────────────────────┐
│  DineFlow.Desktop  │  │   DineFlow.Api     │  │ DineFlow.Kitchen   │
│  WPF / MVVM POS    │  │  Minimal APIs+JWT  │  │ Display (WPF)      │
└─────────┬──────────┘  └─────────┬──────────┘  └─────────┬──────────┘
          │                       │                       │
          └───────────────┬───────┴───────────┬───────────┘
                          ▼                   ▼
              ┌────────────────────┐  ┌────────────────────┐
              │ DineFlow.Application│ │   DineFlow.AI      │
              │ services, receipts, │ │ copilot, forecast, │
              │ permissions, pricing│ │ menu engineering   │
              └─────────┬──────────┘ └─────────┬──────────┘
                        ▼                      ▼
              ┌────────────────────┐  ┌────────────────────┐
              │ DineFlow.Domain    │  │ DineFlow.Infra     │
              │ entities + rules   │  │ EF Core / storage  │
              └────────────────────┘  └────────────────────┘
```

- **Domain** — pure entities, enums and invariants. No framework references.
- **Application** — use-case services (`OrderService`, `PaymentService`, `InventoryService`, `AnalyticsService`, `ReceiptService`), permission constants, business validators.
- **Infrastructure** — `DineFlowDbContext`, EF Core mappings, repositories / unit of work, JWT auth, seeding, offline sync queue.
- **AI** — provider abstraction (OpenAI-compatible) with a deterministic offline implementation used when no key is present.
- **Desktop / KitchenDisplay / Api** — three presentation hosts over the *same* service layer, so the till and the API can never disagree about a total.

Deep dive: [docs/02-architecture.md](docs/02-architecture.md)

## Quick start

Prerequisites: **.NET 8 SDK** (Windows 10/11 for the two WPF hosts).

```powershell
git clone https://github.com/hamids-ai-automations/dineflow-ai-restaurant-pos.git
cd dineflow-ai-restaurant-pos
dotnet build DineFlow.sln -c Debug
dotnet test  DineFlow.sln -c Debug
```

Run the point of sale:

```powershell
dotnet run --project src\DineFlow.Desktop
```

Run the kitchen display (second screen / second terminal):

```powershell
dotnet run --project src\DineFlow.KitchenDisplay
```

Run the headless API (for integrations and the smoke suite):

```powershell
$env:ASPNETCORE_URLS="http://localhost:5080"
dotnet run --project src\DineFlow.Api
```

## Default credentials

Seeded on first launch of a fresh database:

| Field | Value |
| --- | --- |
| Username | `admin` |
| Password | `DineFlow@2026!` |
| Role | Administrator (all permissions) |

Change this immediately in any environment that is not a demo. The seeded branch is `LHR-01`.

## Where data lives

| Host | Database | Path |
| --- | --- | --- |
| Desktop | SQLite | `%LOCALAPPDATA%\DineFlow\dineflow.db` |
| Kitchen display | SQLite | same file as the desktop host |
| API | SQLite or PostgreSQL | `ConnectionStrings:Default` in `appsettings.json` |

Keeping the database under `%LOCALAPPDATA%` means an application upgrade or a re-publish never overwrites live trading data. Switch to PostgreSQL by setting `"Database": { "Provider": "Postgres" }` plus a connection string.

## Project layout

```
DineFlow.sln
Directory.Build.props            shared version, nullable, implicit usings
src/
  DineFlow.Domain/               entities, enums, value objects
  DineFlow.Application/          services, permissions, receipts
  DineFlow.Infrastructure/       EF Core, repositories, auth, seeding
  DineFlow.AI/                   copilot, forecasting, menu engineering
  DineFlow.Desktop/              WPF POS + manager console
  DineFlow.KitchenDisplay/       WPF kitchen board
  DineFlow.Api/                  minimal API host
tests/
  DineFlow.Tests/                xUnit suite (27 tests)
docs/                            reference analysis, architecture, runbooks
old code/                        study material only — never compiled or shipped
```

> `old code/` holds the vendor's Rest POS v3.2.2 package purely as a functional reference. Nothing in it is referenced by the solution, and no code, resource or brand asset was copied from it.

## HTTP API

Base URL `http://localhost:5080`. All `/api/*` routes require a bearer token except `/api/auth/login`.

| Method | Route | Purpose |
| --- | --- | --- |
| POST | `/api/auth/login` | Issue JWT |
| GET | `/api/auth/me` | Current identity + permissions |
| GET | `/api/menu` | Categories, items, variants, modifiers |
| GET | `/api/orders/open` | Open tickets for the branch |
| GET | `/api/orders/{id}` | Ticket with lines and payments |
| POST | `/api/orders` | Create ticket (dine-in / takeaway / delivery) |
| POST | `/api/orders/{id}/lines` | Add line (+ modifiers, notes) |
| DELETE | `/api/orders/{id}/lines/{lineId}` | Void line with reason |
| POST | `/api/orders/{id}/discount` | Apply discount (approval-aware) |
| POST | `/api/orders/{id}/send-to-kitchen` | Fire ticket to stations |
| POST | `/api/orders/{id}/payments` | Tender payment |
| POST | `/api/orders/{id}/complete` | Settle and close ticket |
| GET | `/api/orders/{id}/receipt` | Receipt document (`text/plain` or ESC/POS bytes) |
| GET | `/api/kitchen/queue` | Station queue with elapsed time |
| POST | `/api/kitchen/lines/{lineId}/status` | Advance dish state |
| GET | `/api/reports/dashboard` | KPI snapshot |
| GET | `/api/inventory/ingredients` | Stock levels |
| GET | `/api/inventory/low-stock` | Below-par ingredients |
| POST | `/api/inventory/{ingredientId}/adjust` | Stock adjustment with movement record |
| GET | `/api/copilot/briefing` | Shift briefing |
| POST | `/api/copilot/ask` | Ask the copilot a question |

## Permissions

Roles map to granular permission constants (`DineFlow.Application.Security.Permissions`):

`PosCreateOrder`, `PosVoidOrder`, `PosApplyDiscount`, `PosApproveLargeDiscount`, `PosRefund`, `PosReprintReceipt`, `KitchenView`, `KitchenUpdateStatus`, `InventoryView`, `InventoryAdjust`, `InventoryPurchase`, `InventoryManageItems`, `MenuManage`, `EmployeeManage`, `ReportsView`, `SettingsManage`, `CashSessionManage`, `AiUse`, `AiApproveAction`, `CustomerManage`.

Every API route and every destructive UI action is gated on one of these; the seam is covered by `PermissionsTests`.

## Testing

```
dotnet test DineFlow.sln -c Debug
Passed: 27, Failed: 0, Skipped: 0, Total: 27
```

Coverage: pricing (discounts, tax, rounding, modifiers), order workflow state machine, permission matrix, receipt document layout and ESC/POS output, inventory deduction. Manual end-to-end validation of the desktop + kitchen + receipt loop is logged in [docs/06-testing-and-validation.md](docs/06-testing-and-validation.md).

## Documentation

| Document | Contents |
| --- | --- |
| [01 Reference analysis](docs/01-reference-analysis.md) | What Rest POS v3.2.2 does, module by module, and how DineFlow AI maps to it |
| [02 Architecture](docs/02-architecture.md) | Layers, DI composition, persistence, desktop MVVM, KDS |
| [03 Workflows](docs/03-workflows.md) | Order, kitchen, payment, receipt, inventory lifecycles |
| [04 AI capabilities](docs/04-ai.md) | Copilot design, providers, offline fallback, guardrails |
| [05 Security](docs/05-security.md) | Auth, permission matrix, audit, secrets, data protection |
| [06 Testing & validation](docs/06-testing-and-validation.md) | Automated suite + dated manual verification evidence |
| [07 Setup & run](docs/07-setup-and-run.md) | Configuration, PostgreSQL, publishing, troubleshooting |
| [08 Roadmap](docs/08-roadmap.md) | Shipped in 1.0 and what comes next |
| [09 Delivery report](docs/09-project-report.md) | Release evidence, coverage against the reference, known gaps |

## Roadmap

v1.0.0 ships the full till-to-kitchen loop, receipts, inventory, reports and copilot. Next up, in risk order: crash-safe ticket recovery, physical ESC/POS printing, the offline sync queue, cash close-out reporting, then multi-terminal locking and station routing. Full detail in [docs/08-roadmap.md](docs/08-roadmap.md).

## License & attribution

MIT — see [LICENSE](LICENSE).

DineFlow AI is an independent, clean-room implementation. *Rest POS* is a third-party commercial product; it is referenced here only as a functional benchmark. No proprietary source, database schema, artwork or trademark from that product is included or redistributed in this repository.

Built by [Muhammad Hamid](https://github.com/hamids-ai-automations).
