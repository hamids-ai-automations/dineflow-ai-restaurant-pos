# 05 — Security model

DineFlow AI handles cash, discounts and prices, so authorisation is explicit rather than implied by "who is logged in". This document states exactly what protects what.

## 1. Authentication

### Desktop and kitchen display

- Both hosts open a modal sign-in window before the shell exists. No shell, no data.
- Credentials verified by `AuthService.AuthenticateAsync` against `Employee.PasswordHash` / `PasswordSalt`.
- On success the resolved permission set is attached to the scoped `IUserContext`; every subsequent service call authorises against it.

### API

- `POST /api/auth/login` returns a signed JWT (`IssuedToken`) carrying `NameIdentifier`, `Name`, `Role`, `branch`, plus one `perm` claim per granted permission.
- Validation is strict: issuer, audience, signing key, lifetime, 1-minute clock skew, `HMACSHA256`.

`JwtOptions` handles two real-world footguns:

1. **No key configured** → an ephemeral random key is generated and a console warning is printed. Tokens then do not survive a restart, which is the correct trade-off for a demo, and impossible to ship silently to production without noticing.
2. **Key shorter than 32 bytes** → SHA-256 expansion, because HMAC-SHA256 needs a 256-bit key and a short key otherwise fails at signing time with an obscure error.

Keys are read from `Jwt:Key` or the `DINEFLOW_JWT_KEY` environment variable and are never committed to the repository.

## 2. Password storage

`PasswordHasher` uses **PBKDF2-HMAC-SHA256**: 120,000 iterations, 16-byte random salt per user, 32-byte derived key, comparison via `CryptographicOperations.FixedTimeEquals` (constant time). A per-user salt means identical passwords produce different hashes; iteration count is a deliberate balance between resistance to offline attack and acceptable till-login latency on modest hardware.

PINs (for quick operator switching) are hashed with the same primitive and stored in `Employee.PinHash`.

## 3. Authorisation: permissions, not role names

`DineFlow.Application.Security.Permissions` defines 20 permission constants across POS, kitchen, inventory, back office and AI. Business logic checks a permission; it never tests `Role == "Manager"`.

| Permission | Administrator | Manager | Cashier | Waiter | Kitchen |
| --- | :-: | :-: | :-: | :-: | :-: |
| `pos.order.create` | ✅ | ✅ | ✅ | ✅ | — |
| `pos.order.void` | ✅ | ✅ | — | — | — |
| `pos.discount.apply` | ✅ | ✅ | ✅ | — | — |
| `pos.discount.approve` | ✅ | ✅ | — | — | — |
| `pos.refund` | ✅ | ✅ | — | — | — |
| `pos.receipt.reprint` | ✅ | ✅ | ✅ | — | — |
| `kitchen.view` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `kitchen.status.update` | ✅ | ✅ | — | — | ✅ |
| `inventory.view` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `inventory.adjust` | ✅ | ✅ | — | — | — |
| `inventory.purchase` | ✅ | ✅ | — | — | — |
| `inventory.items.manage` | ✅ | ✅ | — | — | — |
| `menu.manage` | ✅ | ✅ | — | — | — |
| `employee.manage` | ✅ | ✅ | — | — | — |
| `reports.view` | ✅ | ✅ | ✅ | — | — |
| `settings.manage` | ✅ | — | — | — | — |
| `cash.session.manage` | ✅ | ✅ | ✅ | — | — |
| `ai.use` | ✅ | ✅ | ✅ | ✅ | — |
| `ai.action.approve` | ✅ | ✅ | — | — | — |
| `customer.manage` | ✅ | ✅ | ✅ | ✅ | — |

The matrix is data, so it is testable (`PermissionsTests`) and reviewable in a diff.

### Escalation thresholds

| Threshold | Value | Effect |
| --- | --- | --- |
| `LargeDiscountThresholdPercent` | 15 % | Discounts above this require `pos.discount.approve` |
| `LargeRefundThreshold` | Rs 5,000 | Refunds above this require `pos.refund` plus manager approval |

## 4. Request-scoped identity (a real bug, fixed)

Business services take `IUserContext` to stamp the actor. In the API, the ambient context **must** be scoped per request and populated after authentication:

```csharp
app.UseAuthentication();

// after UseAuthentication(): before it, HttpContext.User is still anonymous
app.Use(async (ctx, next) => { /* resolve scoped IUserContext from claims */ await next(); });

app.UseAuthorization();
```

Two failure modes were observed while building this and are now pinned:

- Populating the context **before** `UseAuthentication()` yields an anonymous principal and every permission check fails with 403 while the token is perfectly valid.
- Registering the desktop's singleton `IUserContext` in the API leaks one request's operator into the next request on the same worker. `builder.Services.AddScoped<IUserContext, UserContext>()` overrides it for the API host only.

## 5. Audit trail

`AuditLog` rows capture actor, action, entity type, entity id, before/after JSON and UTC timestamp for: line void, ticket void, discount applied, large discount approved, stock adjustment, cash session close, receipt reprint, permission or credential change. `AiInteractionLog` does the same for copilot calls.

Audit rows are append-only by convention: no service exposes an update or delete path for them.

## 6. Secrets and configuration

| Secret | Source | Committed? |
| --- | --- | --- |
| AI provider key | `DINEFLOW_AI_API_KEY`, then `Ai:ApiKey` | Never — `appsettings.json` ships `Enabled: false` and an empty key |
| JWT signing key | `Jwt:Key` or `DINEFLOW_JWT_KEY` | Never — empty in the committed file, ephemeral at runtime if unset |
| Database connection | `ConnectionStrings:Default` | Only the SQLite default path, which contains no credential |
| Seeded demo password | `DatabaseSeeder` | Yes, intentionally: it is a documented demo credential and must be changed on install |

`.gitignore` excludes `*.db`, `*.db-shm`, `*.db-wal`, `bin/`, `obj/`, `.vs/`, `*.user` and the vendor `old code/` tree.

## 7. Data protection

- **At rest**: the SQLite file sits under `%LOCALAPPDATA%\DineFlow`. Optional at-rest protection: enable BitLocker or move to PostgreSQL with TLS.
- **Backups**: copy `dineflow.db` after closing the app, or use `VACUUM INTO` for a hot copy. Never copy `-wal` / `-shm` without the main file.
- **Least data**: the copilot context is a numeric/aggregate read model — no customer names, no card data, no credentials leave the machine. Card payments are recorded as a method and an amount, never as a PAN; a real terminal integration would keep the PAN inside the terminal.
- **PII**: `Customer` holds name, phone and email for loyalty; there is no payment instrument storage anywhere in the schema.

## 8. Boundary conditions worth stating

- This is a **local-first** product. It is not hardened to be exposed directly to the public internet: the API has no rate limiting, no TLS termination and no CORS policy beyond defaults. Put it behind a reverse proxy with TLS and authentication if it must be reachable remotely.
- The demo credential in the docs is a deliberate trade-off for evaluability. **Change it on install.** `AuthService.ChangePasswordAsync` verifies the current password first.
- There is no penetration test on this release. The permission matrix and audit trail are design controls, not an assurance certificate.
