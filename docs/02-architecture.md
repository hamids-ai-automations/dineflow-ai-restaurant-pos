# 02 — Architecture

DineFlow AI is a layered .NET 8 solution with three presentation hosts over one business core. The single most important architectural rule: **the desktop till, the kitchen display and the HTTP API all resolve the same application services**. A total computed at the counter and a total returned by `GET /api/orders/{id}` are produced by the same code.

## 1. Solution map

| Project | Target | References | Responsibility |
| --- | --- | --- | --- |
| `DineFlow.Domain` | `net8.0` | — | Entities, enums, invariants. No EF, no UI, no I/O |
| `DineFlow.Application` | `net8.0` | Domain | Use-case services, pricing, receipts, permissions |
| `DineFlow.AI` | `net8.0` | Domain, Application | Copilot and analytical services over `ICopilotContext` |
| `DineFlow.Infrastructure` | `net8.0` | Domain, Application, AI | EF Core (`Sqlite`, `Npgsql`), repositories, auth, seeding, clock |
| `DineFlow.Desktop` | `net8.0-windows` | Domain, Application, AI, Infrastructure | WPF MVVM POS + manager console |
| `DineFlow.KitchenDisplay` | `net8.0-windows` | Domain, Application, Infrastructure | WPF kitchen board |
| `DineFlow.Api` | `net8.0` | Domain, Application, AI, Infrastructure | Minimal API + JWT |
| `DineFlow.Tests` | `net8.0` | Domain, Application, AI, Infrastructure | xUnit suite |

`Directory.Build.props` centralises `LangVersion=latest`, `Nullable=enable`, `ImplicitUsings=enable`, product/author metadata and version `1.0.0`.

## 2. Composition root

Both WPF hosts use `Microsoft.Extensions.DependencyInjection` with the same extension:

```csharp
services.AddDineFlow(configuration);      // Infrastructure + Application + AI
await DatabaseInitializer.InitializeAsync(Services);  // ensure schema + seed
```

`AddDineFlowInfrastructure` reads `Database:Provider` and `ConnectionStrings:Default`, registers the `DbContext`, repositories, unit of work, `SystemClock`, hashing and auth services. `AddDineFlowApplication` registers `OrderService`, `InventoryService`, `AnalyticsService`, `ReceiptService`, `PricingCalculator`. `AddDineFlowAi` registers the language-model provider and copilot, reading the key from `DINEFLOW_AI_API_KEY` first and configuration second — a key is never required to start.

The desktop host builds its own configuration in `App.xaml.cs` and injects an in-memory override for the connection string so the database always resolves under `%LOCALAPPDATA%\DineFlow`:

```csharp
["ConnectionStrings:Default"] = $"Data Source={Path.Combine(dataDirectory, "dineflow.db")}"
```

That override is why a re-publish or upgrade cannot destroy live trading data.

## 3. Persistence

- **Provider-agnostic**: SQLite by default (zero install, a single file), PostgreSQL by configuration.
- **`DineFlowDbContext`** maps the aggregate roots with explicit `IEntityTypeConfiguration` blocks: money as `decimal`, enums as ints, UTC timestamps, indexes on order number, kitchen state and ingredient low-stock queries.
- **`DatabaseInitializer`** runs `EnsureCreated` semantics plus `DatabaseSeeder` on first run: tenant, branch `LHR-01`, zones and 12 tables, 6 categories, full menu with variants and modifier groups, 16 ingredients with par levels and recipes, employees with roles, and the `admin` account.
- **`DineFlowDbContextFactory`** exists only for `dotnet ef` tooling and points at a throwaway design-time file; the running app never uses it.
- **Repositories / unit of work** (`Repositories.cs`, `IRepository<T>`) keep the application layer free of EF types; services receive `IUnitOfWork`.

### SQLite-specific decisions

Two behaviours are worth recording because they bit the build and are now handled deliberately:

1. **`decimal` cannot be `ORDER BY`-ed in SQLite.** Low-stock queries order by `(double)ingredient.CurrentStock` and filter on par level in memory rather than casting in SQL — same result, provider-safe.
2. **EF change tracking on new child entities.** When a line and its modifiers are added to an existing order, they are explicitly `AddAsync`-ed instead of relying on navigation-graph discovery, which would otherwise mark them `Modified` and produce an `INSERT` failure on a missing primary key.

## 4. Desktop host (WPF, MVVM)

- `MainWindow` is the shell: a radio-button navigation rail (`Point of sale`, `Floor & tables`, `Inventory`, `Reports`, `AI copilot`), a content host and a `Sign out` action.
- Each view has a view-model that talks only to application services: `PosViewModel` (ticket building, `SendToKitchenCommand`, `TakePaymentCommand`, `PrintReceiptCommand`), `InventoryViewModel`, `ReportsViewModel`, `CopilotViewModel`, `FloorViewModel`.
- `AsyncRelayCommand` implements `ICommand` with async execution and `RaiseCanExecuteChanged`. Commands are re-evaluated when their inputs change — see the fix in [CHANGELOG](../CHANGELOG.md#100--2026-12-02): `OrderId`'s setter now raises `CanExecuteChanged` on `SendToKitchenCommand`, otherwise the button stays disabled after loading a persisted ticket.
- Login is a modal window that authenticates through `AuthService`, stores the permission set on a scoped `IUserContext`, and only then shows the shell.
- Unhandled dispatcher exceptions surface as a message box rather than killing the till.

## 5. Kitchen display host

- Separate WPF app with its own station sign-in (`station sign in` window) so a display can be locked to `Fryer`, `Grill`, `Cold` or `Bar`.
- `KitchenBoardViewModel` polls the same `OrderService` / `IUnitOfWork` used by the till, groups by station, and renders per-dish cards.
- Each card exposes `Start`, `Ready`, `Bump`, `Recall`, gated on `KitchenUpdateStatus`. State transitions write `StartedUtc` / `ReadyUtc` on the line so elapsed-time escalation ("LATE") is derived from data, not from a UI timer.
- A card is a leaf `DataItem`; parent containers aggregate several tickets. Automation and tests must target the leaf, which is why the validation scripts in `06-testing-and-validation.md` search by ticket text rather than by index.

## 6. API host

- Minimal APIs in `Program.cs`, grouped by concern (auth, menu, orders, kitchen, reports, inventory, copilot).
- JWT bearer auth. Two ordering rules that matter:
  1. The scoped `IUserContext` **must** be populated by a middleware registered after `UseAuthentication()` and before `UseAuthorization()`, otherwise every permission check sees an anonymous principal.
  2. A configured signing key shorter than 256 bits is expanded deterministically via SHA-256 before `SymmetricSecurityKey`, so short demo keys still produce valid HMAC-SHA256 tokens.
- Route registration order: `/api/orders/{id:guid}/receipt` is mapped **before** `app.Run()` and carries `.RequireAuthorization().RequirePermission(Permissions.PosReprintReceipt)`. A receipt endpoint registered after the app starts simply never exists.
- Every mutating endpoint takes `IUserContext` where an actor is required, so `AuditLog` rows carry a real employee id.

## 7. AI layer

`DineFlow.AI` depends on Domain and Application only. It reads the world through `ICopilotContext` (today's sales, open tickets, low stock, table state, category mix) so it can be unit tested without a database and so the same copilot answers both from the desktop and from `/api/copilot/*`.

- `ILanguageModelProvider` — OpenAI-compatible HTTP implementation plus `OfflineLanguageModel`, a deterministic template/rule engine.
- Selection happens at composition: a key means the remote provider, no key means offline. Business logic never branches on which one is active.
- Every copilot call is optionally logged to `AiInteractionLog` (prompt, provider, token accounting, outcome) for traceability.

Details in [04-ai.md](04-ai.md).

## 8. Cross-cutting conventions

| Concern | Convention |
| --- | --- |
| Time | `ISystemClock` is injected everywhere; all persisted timestamps are UTC; display converts to local |
| Money | `decimal` end to end, rounding applied at the line and again at the total, tax computed per branch `TaxRate` |
| Errors | `Result` type in the application layer; hosts translate to UI state or HTTP status (`400 / 401 / 403 / 404 / 409`) |
| Authorisation | Permission constants checked in the application layer, not only in the host |
| Logging | `ILogging` abstractions; API uses ASP.NET Core logging, desktop writes to `%LOCALAPPDATA%` where configured |
| Config | `appsettings.json` per host, environment variables override (`DINEFLOW_AI_API_KEY`) |
