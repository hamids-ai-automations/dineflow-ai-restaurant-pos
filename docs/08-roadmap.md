# 08 — Roadmap

The ordering principle is **operational risk first**: a restaurant loses money through a wrong price, a lost ticket or an unexplained void far more often than through a missing feature. Everything below is sequenced against that.

## 1.0.0 — shipped

Point of sale, kitchen display, inventory, reports, AI copilot, REST API, auth and permissions, receipts, audit log, SQLite/PostgreSQL persistence, 27 automated tests, documentation set.

## 1.1 — Durability on real hardware (next)

| Item | Why now |
| --- | --- |
| Crash-safe ticket recovery | A till that reboots mid-service must reopen the same open tickets. Requires a durable open-ticket journal and a startup reconciliation pass. |
| Physical ESC/POS printing | The receipt model and payload already exist; this is the printer driver/port path plus paper-width profiles. |
| Offline sync queue activation | `SyncQueueEntry` is modelled but nothing drains it. Multi-terminal sites need store-and-forward before they trust a second till. |
| Cash session close-out report | Shift variance is recorded but not presented as a reconciliation sheet a manager can sign. |
| Backup and restore command | `VACUUM INTO` hot copy plus a documented restore path, surfaced in settings. |

## 1.2 — Multi-terminal correctness

| Item | Why |
| --- | --- |
| Server-side ticket locking | Two tills editing one ticket is currently a last-write-wins hazard. Optimistic concurrency on `Order` with a row version. |
| Kitchen display station routing | Courses and stations are per dish today; adding explicit course timing and station load balancing prevents the grill from being buried while the fryer idles. |
| Device pairing / terminal identity | Food-safety and cash integrity both need to know *which* terminal did what, not just which operator. |
| Rate limiting and TLS guidance for the API | Required before the API is reachable beyond localhost. |

## 1.3 — Management depth

| Item | Why |
| --- | --- |
| Purchase order lifecycle | Entities exist; receiving, partial receipt and supplier invoice matching are the parts a stock controller actually uses. |
| Recipe-driven depletion | Currently deducts what is configured per item; true recipe explosion (sub-recipe, yield, waste) is what makes cost of goods trustworthy. |
| Rota and labour cost | `Shift` exists as a record; integrating hours against sales gives labour percentage, the second half of prime cost. |
| Customer app / QR ordering | A guest-facing path into the same order model. |

## 1.4 — AI maturity

| Item | Why |
| --- | --- |
| Grounded copilot with tool calls | Today the copilot reads a prepared snapshot. Letting it call the reporting services (with permission checks) makes it answer questions nobody anticipated. |
| Forecast-driven prep sheets | `SalesForecastService` and `InventoryForecastService` produce numbers; binding them to a printable prep list closes the loop. |
| Anomaly alert delivery | `SystemAlert` rows are created; delivery (email, webhook, in-app toast) is missing. |
| Evaluation harness for prompts | Any prompt or model change needs a regression set, or quality silently drifts. |
| Cost and token accounting in the UI | `AiInteractionLog` records usage; showing spend prevents surprise bills. |

## Explicitly not planned

- **Cloud-only operation.** The product is local-first by design; a cloud POS is a different product with a different threat model.
- **Delivery aggregator integrations** before 1.2. Third-party menu sync without terminal identity and locking multiplies the failure surface.
- **Payment card acquiring in-app.** Card data should stay inside certified terminals; we will integrate with a provider, not store instruments.
- **Franchise consolidation** before multi-terminal correctness is done locally.

## Versioning

`MAJOR.MINOR.PATCH` in `Directory.Build.props`. Breaking API or database changes bump `MINOR` while pre-2.0 and always ship with a migration note in `CHANGELOG.md`.
