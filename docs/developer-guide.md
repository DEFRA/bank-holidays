# Developer guide

For developers maintaining DEFRA Bank Holidays after its move to ASP.NET Core on .NET 10. This guide describes the
checked-in implementation; it is not proof of production readiness.

Start with the README for [build and test commands](../README.md#build-and-test) and the
[endpoint list](../README.md#endpoints). Use the [Local Testing Guide](./Local-Testing-Guide.md) to run the service
against a local database. See the [operator guide](./operator-guide.md) for Azure deployment and support, and
[Operations Notes](./Operations-Notes.md) for the full configuration table. Consumers of the API should be pointed to
[Consumer Hand-off](./Consumer-Handoff.md).

## What changed

| Area | Current approach | What this means for maintenance |
|---|---|---|
| Runtime | .NET 10 (`net10.0`), ASP.NET Core Razor Pages plus API controllers; Linux containers on the Defra parent images (`defradigital/dotnetcore`, `defradigital/dotnetcore-development`). | Deploy a rebuilt image, not copied files. The web container listens on port 8080 (`PORT` build argument). |
| API contract | `GET /api/values` keeps the original query-string behaviour and JSON property names; the legacy `GET /api/Values/{anything}` route still works. | Do not change names, routes or status codes without checking [Consumer Hand-off](./Consumer-Handoff.md). |
| Data access | Entity Framework Core 10 on SQL Server (`HolidayContext`) with migrations and the SQL Server retry strategy. | Table and column names match the previous EF6 schema. The README still says "Entity Framework 6"; the code uses EF Core (this is recorded as limitation L3 in [known-limitations](./handover/known-limitations.md)). |
| Authentication | Entra ID bearer tokens through Microsoft.Identity.Web protect the write endpoints; reads stay anonymous. | The app fails closed without Entra configuration. See [Authentication](#authentication). |
| Configuration | `appsettings*.json` plus environment variables (`__` for `:`), with optional Key Vault. | See [Configuration](#configuration). |
| Refresh | Server-side download of `BankHolidays:SourceUrl`, replacing all data in one transaction. | A refresh guard serialises refreshes within one instance only. |
| Scheduled job | A console app (`BankHolidaysUpdateConsoleApp`) built from `Dockerfile.job` calls `POST /Home/Update` with a managed-identity token. | See [The scheduled refresh job](#the-scheduled-refresh-job). |
| Health | `/health/live` and `/health/ready` (database check). | Used by the Container App probes defined in `infra/app.bicep`. |
| Infrastructure | Bicep for Azure Container Apps in `infra/`. | See [infra/README.md](../infra/README.md). Not deployed or validated from this repository. |

## Where to work

Paths are relative to `DEFRA.BankHolidays` (the solution folder) unless stated otherwise:

| Location | Responsibility |
|---|---|
| `DEFRA.BankHolidays/Program.cs` | Command-line migration handling, configuration, authentication setup, service registration, middleware order, health endpoints and route mapping. |
| `DEFRA.BankHolidays/Controllers/ValuesController.cs` | `api/values`: all holidays, `date` check, `start`/`end` working-day count, and the legacy `{id}` route. |
| `DEFRA.BankHolidays/Controllers/HomeController.cs` | `Refresh`, `Update` and `ManualRefresh` POST actions. |
| `DEFRA.BankHolidays/Services/RefreshGate.cs` | Single-instance guard: one refresh at a time. |
| `DEFRA.BankHolidays/DAL/HolidayContext.cs` | EF Core context, table mappings and `ReplaceHolidays`. |
| `DEFRA.BankHolidays/Models/Holidays.cs` | `Holidays`, `EnglandWales`, `Scotland`, `NorthernIreland` and `Event`, with the JSON property names. |
| `DEFRA.BankHolidays/Migrations` | EF Core migration `InitialCreate`, the model snapshot and `MigrationCommands.cs` (`--migrate`, `--script`). |
| `DEFRA.BankHolidays/Health` | `DatabaseHealthCheck` and `SqlDatabaseProbe` (`SELECT 1`, 5-second command timeout). |
| `DEFRA.BankHolidays/Settings` | `AuthorizationPolicies`, `HolidaySourceOptions`, `KeyVaultConfigurationExtensions`, `TelemetrySettings`. |
| `DEFRA.BankHolidays/Pages` | Razor Pages: home page with the Refresh button (`Index.cshtml`), `Error`, shared layout. |
| `DEFRA.BankHolidays/Scripts/Powershell/DEFRA.BankHolidays.Update.ps1` | Operator script that posts to `/home/update` with an optional bearer token. |
| `BankHolidaysUpdateConsoleApp/Program.cs` | The scheduled refresh job. |
| `DEFRA.BankHolidays.Tests` | MSTest unit and integration tests. |
| Repository root `Database/002_EfCoreBaseline.sql` | One-time script for databases created by the former EF6 model. |
| Repository root `infra/` | Bicep, the DBA grant script and the Entra scripts. |
| Repository root `Dockerfile`, `Dockerfile.job`, `dev-entrypoint.sh` | Web image (development and production targets), job image, and the development-target entrypoint. |
| Repository root `tests/Accessibility` | WCAG scan configuration (desktop and 320 px mobile); results are in [accessibility](./accessibility/README.md). |

## Endpoints

| Method and path | Auth | Behaviour |
|---|---|---|
| `GET /api/values` | Anonymous | All holidays as JSON; `204 No Content` when the store is empty (see [Consumer Hand-off](./Consumer-Handoff.md)). |
| `GET /api/values?date=...` | Anonymous | `true` or `false` for an England and Wales bank holiday. |
| `GET /api/values?start=...&end=...[&includeFirstDate=true]` | Anonymous | Working days after `start` up to and including `end`, excluding weekends and England and Wales bank holidays. |
| `GET /api/Values/{id}?...` | Anonymous | Legacy route; same behaviour (hidden from Swagger). |
| `POST /Home/Update` | `BankHolidays.Refresh` role | Reads `BankHolidays:SourceUrl` and replaces the data. |
| `POST /Home/Refresh` | `BankHolidays.Refresh` role | Replaces the data with JSON in a form field named `data`; kept for compatibility. |
| `POST /Home/ManualRefresh` | Anonymous with antiforgery token | Same server-side refresh as `Home/Update`; used by the home-page button. It accepts no caller-supplied data or URL. |
| `GET /`, `/Home`, `/Home/Index` | Anonymous | Home page. |
| `GET /health/live`, `/health/ready` | Anonymous | Liveness (no dependencies) and readiness (database). |
| `GET /swagger`, `/Help` | Anonymous | Swagger UI; `/Help` redirects to it. |

Refresh results: `200` success, `502` when the source is unavailable or returns invalid data, `409` while a refresh is
running in the same instance, `500` for a save failure; `Home/Refresh` returns `400` for invalid supplied JSON. Details
are logged, not returned. The Razor home page maps these to user messages in `Index.cshtml`.

Two behaviours are set in `Program.cs` for compatibility: Newtonsoft.Json with the default contract resolver (no
camelCase), and `text/html` added as a supported media type of the JSON formatter. Do not remove either without
checking consumers.

## Startup behaviour

`Program.cs` runs in this order:

1. `MigrationCommands.Parse(args)`: if `--migrate` or `--script <path>` is present, the app builds a configuration
   only, runs the command and exits (`0` success, `1` failure; `2` for an invalid argument) without starting the web host.
2. `AddOptionalKeyVault()` adds Key Vault secrets when `KeyVault:Uri` is set.
3. `ConnectionStrings:HolidayContext` is required; the app throws if it is missing.
4. Services are registered: options validation for `BankHolidays` (checked on start), the named HTTP client with the
   configured timeout, `RefreshGate`, `HolidayContext` with `EnableRetryOnFailure()`, optional Application Insights,
   the database probe and health checks, authentication and authorization, and Swagger.
5. If `ApplyMigrationsOnStartup` is `true`, migrations are applied (with a warning outside Development).
6. Middleware order: developer exception page (Development) or `/Home/Error` handler plus HSTS, request localisation
   (`en-GB` only), static files, Swagger, routing, authentication, authorization, then health, Razor Pages and
   controller routes.

The `/Home/Error` handler is registered outside Development, but `HomeController` has no `Error` action and the
Razor routes added for `Home` and `Home/Index` do not include it. Check that path in a deployed environment before
relying on it.

## Authentication

- Authorization policy and role are both `BankHolidays.Refresh` (`Settings/AuthorizationPolicies.cs`). Keep the role
  value in step with the app role created by `infra/entra/New-BankHolidaysEntraRegistration.ps1`.
- When `AzureAd:TenantId` and `AzureAd:ClientId` are set, `AddMicrosoftIdentityWebApi` validates tokens and the policy
  requires an authenticated user with that role.
- When they are not set, the app starts only in Development with `Authentication:AllowAnonymousWritesInDevelopment`
  set to `true` (the value in `appsettings.Development.json`); the policy then allows everyone. Outside Development it
  throws at start-up.
- `Home/ManualRefresh` is an intentional anonymous write exception protected only by antiforgery validation. See
  [Operations Notes](./Operations-Notes.md#refreshing-the-data).
- Real Entra token validation has not been exercised against a tenant. The tests replace the token validation step
  (`TestAuthHandler`).

## Data access

- `HolidayContext` maps the original table names (`Holidays`, `EnglandWales`, `Scotland`, `NorthernIreland`, `Event`),
  `<Navigation>_Id` foreign-key columns and `datetime` for event dates, so existing databases keep working.
- `ReplaceHolidays` deletes the event and division rows and the holidays row and adds the new data in one
  `SaveChanges`. The child rows are principals of the foreign keys, so they must be deleted explicitly; this fixes
  earlier behaviour that left old rows behind on every refresh (see [Operations Notes](./Operations-Notes.md#refreshing-the-data)).
- The schema is never created or changed by the app by itself.

### Schema and migrations

| Command | Effect |
|---|---|
| `dotnet DEFRA.BankHolidays.dll --migrate` | Applies pending migrations and exits. |
| `dotnet DEFRA.BankHolidays.dll --script <path>` | Writes an idempotent T-SQL script for all migrations and exits. |

- The single migration is `20261127160242_InitialCreate`.
- Databases created by the former EF6 model must run `Database/002_EfCoreBaseline.sql` once before the first EF Core
  migration run. It records `InitialCreate` as applied. Do not run it on a new, empty database.
- The runtime identity has data access only (no DDL). Run migrations with an administrative identity, once per
  deployment, not from every replica. Leave `ApplyMigrationsOnStartup` off outside local development.
- [Operations Notes](./Operations-Notes.md#database-schema-and-migrations) mentions `Database\001_InitialCreate.sql`;
  that file is not in `Database/` (only `002_EfCoreBaseline.sql` is). Generate the script with `--script` instead.

## The scheduled refresh job

`BankHolidaysUpdateConsoleApp/Program.cs` is a console app (`net10.0`, `Azure.Identity` only) packaged by
`Dockerfile.job`. It POSTs to the existing update endpoint and reports the outcome through its exit code.

| Setting | Behaviour |
|---|---|
| `BANKHOLIDAYS_UPDATE_URL` | Required absolute http(s) URL of the update endpoint. Missing or invalid: exit `2`. |
| `BANKHOLIDAYS_ALLOW_HTTP` | `true` allows an `http` URL (local testing only); otherwise `http` exits `2`. |
| `BANKHOLIDAYS_UPDATE_TIMEOUT_SECONDS` | Optional positive integer; default `300`. Invalid: exit `2`. |
| `BANKHOLIDAYS_TOKEN_SCOPE` | When set, a token for that scope is requested with `DefaultAzureCredential` and sent as a bearer token. In Azure, `AZURE_CLIENT_ID` selects the managed identity. When unset, no token is sent (only works against an app allowing anonymous writes, such as local Development). |

Exit codes: `0` on HTTP 200; `1` for any other status, timeout, cancellation (SIGTERM or Ctrl+C), request failure or
token failure; `2` for configuration errors. Redirects are not followed, so a login page is never reported as
success. After a timeout or cancellation the server-side outcome is unknown.

The scheduled job's schedule, identity and image reference are defined in `infra/app.bicep`; see the
[operator guide](./operator-guide.md#the-refresh-job).

## Configuration

The full table (keys, defaults, SQL authentication variants, Key Vault and telemetry) is in
[Operations Notes](./Operations-Notes.md#configuration); it is not repeated here. Developer-relevant points:

- `appsettings.json` holds defaults; `appsettings.Development.json` holds a LocalDB connection string and allows
  anonymous writes. The `Production`, `SIT` and `UAT` files hold on-premises SQL Server connection strings with
  integrated security, from the original deployment; deployed Azure environments override the setting through
  `ConnectionStrings__HolidayContext`.
- `BankHolidays:SourceUrl` must be an absolute http(s) URL and `SourceTimeoutSeconds` greater than zero, or the app
  does not start.
- `KeyVault:Uri` must be an absolute `https` URL if set.
- The Application Insights connection string comes from `ApplicationInsights:ConnectionString` or
  `APPLICATIONINSIGHTS_CONNECTION_STRING`, first non-empty wins. Excluding `/health/*` from telemetry is not
  configured.
- The Swagger UI is enabled in every environment and `AllowedHosts` defaults to `*` (the Bicep sets it to the
  application host name).

## Build and run

Commands are in the README: [build and test](../README.md#build-and-test) and
[containerisation](../README.md#containerisation). Build arguments for both Dockerfiles:

| Argument | Used for |
|---|---|
| `PARENT_VERSION` | Parent image tag, default `2.1.9-dotnet10.0`. |
| `PORT` | Web image port, default `8080`. |
| `BUILD_VERSION`, `VCS_REF`, `BUILD_DATE` | Production-stage labels `org.opencontainers.image.version`, `revision` and `created`; defaults `unversioned`, `unknown`, `unknown`. |

The production web image installs `icu-libs` and `icu-data-full` and sets `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false`,
because the app uses the `en-GB` culture and the parent image is globalization-invariant. The `development` target
runs `dev-entrypoint.sh` (`dotnet watch`). Neither Dockerfile runs `dotnet test`; run the tests separately. `.dockerignore`
excludes `Database/`, `docs/`, `infra/`, `reports/`, `*.md` and `*.log` from the build context.

## Tests and verification boundaries

Run `dotnet test DEFRA.BankHolidays\DEFRA.BankHolidays.sln -c Release` from the repository root. The handover records
73 passing tests (see [validation](./handover/validation.md)); the [Local Testing Guide](./Local-Testing-Guide.md)
still says 68 (recorded as L3).

| Test area (in `DEFRA.BankHolidays.Tests`) | Covers |
|---|---|
| `Controllers` | `ValuesController` and `HomeController` logic. |
| `Integration` | API contract, write-endpoint authorization (with a substituted test authentication handler), manual refresh and start-up configuration, through a test application factory. |
| `DAL`, `Migrations`, `Health` | Context behaviour, `--migrate`/`--script` parsing and the readiness check. SQLite is used in tests (`TestDb.cs`), not SQL Server. |
| `Services`, `Settings` | `RefreshGate`, `HolidaySourceOptions`, Key Vault and telemetry settings. |

Not covered by the repository's tests and not verified here: Entra token validation with a real tenant; Azure SQL with
managed identity; Key Vault and Application Insights; the Container Apps job and its schedule; the Bicep templates
and Entra scripts in Azure; both container image builds (restore failed with NU1301 where NuGet was unreachable);
latency and load; screen-reader and voice-control accessibility testing. See
[known-limitations](./handover/known-limitations.md) and [integrations](./handover/integrations.md).

`infra/Test-Templates.ps1` compiles the Bicep, runs negative tests and validates parameter files without calling
Azure (see the [operator guide](./operator-guide.md#validating-the-templates)).

## Compatibility cautions

- Keep `GET /api/values` behaviour, the legacy `{id}` route, JSON property names and `204` on an empty store
  unchanged; the consumer `rpa-inspections-workbench` relies on them.
- Do not call `Home/Update` or `Home/Refresh` from consumers; they need the `BankHolidays.Refresh` role.
- The refresh guard is per instance, and the app does not configure ASP.NET Core Data Protection, so antiforgery keys
  are not shared. The infrastructure therefore sets `maxReplicas` to 1 in its example; raising it needs an app change
  ([infra/README.md](../infra/README.md#known-limits-and-decisions-for-the-owner)).
- Do not add `db_owner` or DDL rights to the runtime identity; the schema is changed only by migrations.
- Do not run the refresh job per replica.
- Known accessibility failures (BH-01 to BH-04) are in [accessibility](./accessibility/README.md). Front-end libraries
  under `wwwroot` (jQuery 1.10.2, Bootstrap 3.0.0 and others) are old and unchanged; the layout loads Font Awesome
  from a public CDN.
- Build warnings NU1903 for `Microsoft.AspNetCore.Mvc.NewtonsoftJson` and `Microsoft.Bcl.Cryptography` are open
  (L2).
