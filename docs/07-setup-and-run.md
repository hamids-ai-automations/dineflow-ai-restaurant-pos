# 07 — Setup and run

## 1. Prerequisites

| Requirement | Version | Notes |
| --- | --- | --- |
| .NET SDK | 8.0 or later | `dotnet --list-sdks` |
| OS | Windows 10 (1809+) / 11 | Required for the two WPF hosts (`net8.0-windows`) |
| SQLite | — | Bundled through `Microsoft.EntityFrameworkCore.Sqlite`; nothing to install |
| PostgreSQL | 13+ | Optional, only if you switch provider |
| Git | any recent | For clone |

The API host and the test project are cross-platform; the desktop and kitchen display are Windows-only by construction.

## 2. Build and test

```powershell
git clone https://github.com/hamids-ai-automations/dineflow-ai-restaurant-pos.git
cd dineflow-ai-restaurant-pos
dotnet restore DineFlow.sln
dotnet build   DineFlow.sln -c Debug
dotnet test    DineFlow.sln -c Debug
```

Expected: `Build succeeded` with 0 warnings and 0 errors, and `Passed: 27, Failed: 0`.

## 3. First run

### Point of sale (desktop)

```powershell
dotnet run --project src\DineFlow.Desktop
```

Or run the built host directly:

```powershell
src\DineFlow.Desktop\bin\Debug\net8.0-windows\DineFlow.Desktop.exe
```

On first launch the app creates `%LOCALAPPDATA%\DineFlow\dineflow.db`, applies the schema and seeds the demo restaurant.

Sign in with `admin` / `DineFlow@2026!` (branch `LHR-01`).

> If `dotnet` reports a missing runtime when launching the exe directly, set `DOTNET_ROOT` to your SDK location, e.g. `$env:DOTNET_ROOT="C:\Program Files\dotnet"`. This bites when the app is started from a shell that has no SDK context.

### Kitchen display

```powershell
dotnet run --project src\DineFlow.KitchenDisplay
```

Sign in at the station prompt with the same operator account, or a dedicated `Kitchen`-role user. The display shares the desktop's SQLite file, so a ticket fired at the till appears on the board without any extra configuration.

Run it on a second monitor or a second machine pointed at the same database.

### API

```powershell
$env:ASPNETCORE_URLS = "http://localhost:5080"
$env:DINEFLOW_JWT_KEY = "change-me-to-at-least-32-bytes-long!!"
$env:DINEFLOW_AI_API_KEY = ""      # optional
dotnet run --project src\DineFlow.Api
```

Then:

```powershell
$body = @{ username = "admin"; password = "DineFlow@2026!" } | ConvertTo-Json
$login = Invoke-RestMethod -Method Post -Uri http://localhost:5080/api/auth/login -Body $body -ContentType application/json
$headers = @{ Authorization = "Bearer $($login.token)" }
Invoke-RestMethod -Uri http://localhost:5080/api/reports/dashboard -Headers $headers
```

The API uses its own connection string from `src\DineFlow.Api\appsettings.json`. Point it at the same file as the desktop if you want one shared dataset:

```json
"ConnectionStrings": { "Default": "Data Source=C:\\Users\\<you>\\AppData\\Local\\DineFlow\\dineflow.db" }
```

## 4. Configuration reference

`src/DineFlow.Desktop/appsettings.json` (kitchen display has an equivalent file):

```json
{
  "Database": { "Provider": "Sqlite" },
  "ConnectionStrings": { "Default": "Data Source=dineflow.db" },
  "Ai": {
    "Enabled": false,
    "Provider": "openai-compatible",
    "BaseUrl": "https://api.openai.com/v1",
    "Model": "gpt-4o-mini",
    "TimeoutSeconds": 20,
    "InputCostPer1KTokens": 0.00015,
    "OutputCostPer1KTokens": 0.0006
  },
  "Branch": { "DefaultCode": "LHR-01" }
}
```

| Key | Effect |
| --- | --- |
| `Database:Provider` | `Sqlite` (default) or `Postgres` / `PostgreSql` |
| `ConnectionStrings:Default` | Provider-specific connection string. The desktop **overrides** this at runtime to `%LOCALAPPDATA%\DineFlow\dineflow.db` on purpose — see below |
| `Ai:Enabled` / `Ai:ApiKey` | Enables the remote model. Key precedence: `DINEFLOW_AI_API_KEY` → `Ai:ApiKey` |
| `Ai:BaseUrl` / `Ai:Model` | Any OpenAI-compatible endpoint and model id |
| `Branch:DefaultCode` | Branch seeded and used when the operator has no explicit branch |

**Why the desktop ignores the connection string in the file:** `App.xaml.cs` injects an in-memory override that points at `%LOCALAPPDATA%\DineFlow\dineflow.db`. That guarantees an upgrade or re-publish never overwrites live trading data. To move the database deliberately, change the target host file path in `App.xaml.cs` rather than the JSON.

## 5. PostgreSQL

1. Create a database, e.g. `CREATE DATABASE dineflow;`
2. Set the provider and connection string in the host you run:

```json
"Database": { "Provider": "Postgres" },
"ConnectionStrings": { "Default": "Host=localhost;Port=5432;Database=dineflow;Username=dineflow;Password=***" }
```

3. Start the host; schema and seed data are created on first run.

SQLite-specific code paths (decimal ordering, provider assumptions) are isolated in the repositories, so switching providers does not require changes in the application layer.

## 6. Publishing a standalone build

```powershell
dotnet publish src\DineFlow.Desktop -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
dotnet publish src\DineFlow.KitchenDisplay -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
dotnet publish src\DineFlow.Api -c Release -r win-x64 --self-contained true
```

Self-contained output runs on a machine without the .NET runtime — the practical choice for restaurant hardware.

## 7. Troubleshooting

| Symptom | Cause | Fix |
| --- | --- | --- |
| `The local database could not be opened` on startup | Database file locked by another instance, or a permissions problem in `%LOCALAPPDATA%\DineFlow` | Close all DineFlow processes; check folder permissions; delete `dineflow.db` to reseed (destroys data) |
| `401` on every API call | Token missing, expired, or the JWT key changed between restarts | Sign in again; set a stable `DINEFLOW_JWT_KEY` |
| `403` with a valid token | Permission missing for that role, or `IUserContext` not populated (middleware order) | Check the role's permission set; the middleware must sit between `UseAuthentication` and `UseAuthorization` |
| `500` from SQLite on an `ORDER BY` | Provider cannot sort `decimal` | Query through the repository methods that cast to `double` for ordering |
| Kitchen board empty after firing a ticket | Display signed into a different station, or a different database file | Sign into the station that owns the dish; confirm both hosts point at the same `.db` |
| `Send to kitchen` greyed out | Command `CanExecute` not re-evaluated after loading a ticket | Fixed in 1.0.0; if it recurs, check that the `OrderId` setter still raises `RaiseCanExecuteChanged` |
| Copilot answers look templated | No API key configured, so the offline model is answering | Set `DINEFLOW_AI_API_KEY` and `Ai:Enabled = true` |
| Receipt prints to a file, not paper | No printer configured on the workstation | Set the default Windows printer, or capture the ESC/POS payload from the API for a raw-port print |

## 8. Uninstall / reset

1. Close the desktop and kitchen display.
2. Back up if you want the data: copy `%LOCALAPPDATA%\DineFlow\dineflow.db`.
3. Delete `%LOCALAPPDATA%\DineFlow` to remove all local data.
4. Delete the cloned folder to remove the code.

There is no installer, no registry entry and no background service — the product is a set of executables plus one database file.
