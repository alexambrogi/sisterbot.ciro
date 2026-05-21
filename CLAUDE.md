# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project Overview

**SisterBot.Ciro** is a .NET 10 Windows background service (`Microsoft.NET.Sdk.Worker`) that continuously synchronizes Italian cadastral property inspection requests (ISPCATA/ISPEZIONE) between two databases:
- **SQL Server** (`API_SISTERBOT` at `192.168.28.26\SQL2019`) — internal SISTERBOT repository
- **MySQL** (`db_apirest` at `192.168.28.20:3306`) — external `azSupportDB`

## Build & Run Commands

```powershell
# Build
dotnet build

# Run locally (debug mode)
dotnet run

# Publish for Windows Service deployment
dotnet publish -c Release

# Install as Windows Service (run as admin after publish)
sc create "SisterBot.Ciro" binPath="<path-to-published-exe>"
sc start "SisterBot.Ciro"
```

## Architecture

### Core Loop (`Worker.cs`)

The service runs a 3-second polling loop in `ExecuteAsync` that calls three private methods in sequence:

1. **`GetRichiesteISPCATAAndTransferToSister`** — Reads new requests from MySQL (`richieste` table, `prodotto IN ('ISPCATA','ISPEZIONE')`, `options='INNOLVA'`, `data_evasione IS NULL`) → creates a `RICHIESTE` record in SQL Server + one `DATI_RICHIESTE` row per request → marks them evaded in MySQL (`data_evasione = CURDATE()`).

2. **`GetRichiesteISPCATAResultAndTransferToAZSupport`** — Reads completed cadastral results from SQL Server (`DATI_IMMOBILI_PROVINCIA` joined through the hierarchy) → groups by `(COD_FISCALE, ALTRO1, ALTRO2)` → inserts into MySQL `risultati_catasto_new` → clears `ALTRO2` on processed rows to prevent re-processing.

3. **`GetRichiesteISPCATAResultVOIDAndTransferToAZSupport`** — Handles completed requests that found no cadastral matches (no `DATI_SOGGETTI` link) → inserts "Nessuna corrispondenza trovata" into MySQL → clears `ALTRO2`.

### Key Domain Types (`Generale.cs`)

- **`StatoRichiesta`** — request lifecycle: `DaFare=0`, `InCorso=1`, `Fatto=2`, `Errore=3`, `InCaricamento=99`
- **`TipoServizio`** — service type; this service always uses `IspezioneCatastale=1`
- **`ToAzSupportCatasti`** — DTO used to build the MySQL insert payload

### Data Linkage

`DATI_RICHIESTE` columns `ALTRO1` and `ALTRO2` act as foreign keys into azSupportDB:
- `ALTRO1` = MySQL `richieste.id`
- `ALTRO2` = MySQL affido ID (`chiamante`)

Clearing `ALTRO2 = NULL` after writing results is the idempotency guard — rows without `ALTRO2` are not re-processed.

### Dependency Injection (`Program.cs`)

Services registered as singletons:
- `ISISTERBOTRepository` → `SqlSISTERBOTRepository` (SQL Server, via `SisterBot.CRUD.Repository.Sql`)
- `IInstance` → `DatabaseMySQL.Instance` (MySQL, via `DatabaseMySQL` project)

All config is loaded from `appsettings.json` into the static `Common` class before the host is built.

### Project References

| Project | Purpose |
|---|---|
| `Helper` | Shared utilities (e.g., `GetValue<T>` extension) |
| `Log.Windows` | Windows EventLog writer |
| `DatabaseMySQL` | MySQL connection wrapper (`IInstance`, `IMethods`) |
| `SisterBot.CRUD.Repository` | Repository interfaces (`ISISTERBOTRepository`) |
| `SisterBot.CRUD.Repository.Sql` | SQL Server EF/ADO.NET implementation |

## Configuration

`appsettings.json` uses the `ConnectionStrings` section for all config (including non-connection values like `DefaultCommandTimeout` and Azure credentials). Sensitive values should be overridden via **User Secrets** (`UserSecretsId` is set in the csproj) for local development.

Sensitive production values to keep out of source control:
- `SisterDatabase` (SQL Server password)
- `AZSupportDB` (MySQL password)
- `ClientSecret` (Azure/Entra app secret)
