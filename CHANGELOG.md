# Changelog

All notable changes to DineFlow AI are documented here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [1.0.0] — 2026-12-02

First public release. Complete till-to-kitchen loop on .NET 8, offline-first, SQLite by default with PostgreSQL as an alternative provider.

### Added

**Solution**

- Seven-project solution: `Domain`, `Application`, `Infrastructure`, `AI`, `Desktop`, `KitchenDisplay`, `Api`, plus an xUnit test project.
- `AddDineFlow(...)` composition root so all three hosts share one service registration.
- `Directory.Build.props` for shared version, nullable context, implicit usings and authorship.

**Point of sale (WPF)**

- Category browse, ticket building, per-line modifiers and notes, quantity control.
- Discounts with an approval threshold for large discounts (15 %).
- Line void with reason; ticket void with reason.
- Cash, card and wallet payment with tendered amount and change calculation.
- Receipt preview and print, plus a reprint permission for closed tickets.
- Manager console views: floor plan (12 tables, 4 zones), inventory, reports, AI copilot.

**Kitchen display (WPF)**

- Station-filtered board with per-dish state machine `Queued → Preparing → Ready → Served`.
- Elapsed-time escalation to `LATE`, bump and recall.
- Independent control of tickets that share a table.

**Inventory and purchasing**

- 16 seeded ingredients with par levels and stock value.
- Append-only stock movement ledger with type and reason.
- Purchase order entities with lines and receiving state.
- Low-stock endpoint and dashboard indicator.
- Recipe-driven deduction at settlement.

**Reports and analytics**

- Revenue, order count, average bill, gross margin, category mix, hourly trading curve, discount and void tracking.

**AI layer**

- `ILanguageModelProvider` abstraction with an OpenAI-compatible HTTP implementation and a deterministic `OfflineLanguageModel`.
- Copilot briefing and free-form Q&A grounded in a prepared numeric snapshot.
- Menu engineering (stars, plough-horses, puzzles, dogs), sales forecast, inventory forecast, anomaly detection, invoice text parsing, marketing copy generation.
- `AiInteractionLog` for usage and cost accounting. The POS never depends on the AI layer.

**HTTP API**

- Minimal API host with 21 documented routes across auth, menu, orders, kitchen, reports, inventory and copilot.
- JWT issuance and validation (issuer, audience, signing key, lifetime, 1-minute clock skew).
- Receipt endpoint returning the rendered document.

**Platform**

- Tenant / branch / zone / table / reservation model.
- Employees, roles, shifts, cash sessions, audit log, offline sync queue, system alerts.
- EF Core with SQLite and Npgsql providers.

**Security**

- PBKDF2-HMAC-SHA256 password hashing, 120,000 iterations, per-user salt, constant-time comparison.
- 20 granular permissions with a role matrix; business logic checks permissions rather than role names.
- Seeded `admin` account for first run, with a documented change-password path.

**Quality**

- 27 automated tests covering pricing, order workflow, permission matrix, receipt document and ESC/POS output, inventory deduction.
- Manual end-to-end verification of the till → kitchen → payment → receipt loop, logged with observed values in `docs/06-testing-and-validation.md`.
- Documentation set `docs/01`–`docs/08`, covering reference analysis, architecture, workflows, AI, security, validation, setup and roadmap.

### Fixed

- `Send to kitchen` stayed disabled after loading an existing ticket, because the command never re-evaluated `CanExecute` when `OrderId` changed. The setter now raises `RaiseCanExecuteChanged`. Found during end-to-end validation, not in a unit test.
- API permission checks failed with 403 on valid tokens when the ambient `IUserContext` was populated before `UseAuthentication()`. The middleware now sits between `UseAuthentication()` and `UseAuthorization()`, and the API registers the context as **scoped** rather than inheriting the desktop's singleton.
- Signing failed with short JWT keys; `JwtOptions` now expands keys below 32 bytes with SHA-256 and generates an ephemeral key with a warning when none is configured.
- SQLite could not `ORDER BY` a `decimal` column; the low-stock query orders by the `double` projection.
- Adding a new `OrderLine` with modifiers was persisted as `Modified` instead of `Added`; both entities are now explicitly added.
- Menu categories were returned without their items; the query now includes the item graph.
- The receipt endpoint sat after `app.Run()` and was therefore unreachable; it is now mapped before the host starts and requires `pos.receipt.reprint`.

### Known limitations

- No automated UI tests for the WPF hosts; they are verified manually.
- No physical ESC/POS printer exercised in this release — the payload is verified as text.
- The offline sync queue is modelled but nothing drains it yet.
- Single-writer assumption: two tills editing one ticket is not protected by optimistic concurrency.
- No load, performance or penetration testing performed.

## [Unreleased]

See [docs/08-roadmap.md](docs/08-roadmap.md) for the planned order of work.
