# Validation

What was run, with what result, and what was not.

## Environment

| Item | Value |
|---|---|
| Machine | Windows development machine |
| Tools | .NET SDK 11.0.101 building the `net10.0` target; Docker 29.10.1; git 2.56.1 |
| Database or other backing service | A disposable SQL Server 2022 container (`mcr.microsoft.com/mssql/server:2022-latest`) with SQL authentication. The live gov.uk feed was reachable. Microsoft Entra ID, Key Vault and Application Insights were not used |
| Source | Branch `02-cloud-readiness`; the delivered version is the commit at the tip of that branch |

## Build and unit tests (criteria 2 and 3)

| Check | Command | Result |
|---|---|---|
| Build | `dotnet build DEFRA.BankHolidays.sln -c Release` (in `DEFRA.BankHolidays`) | Succeeded: 0 errors, 8 warnings, all NU1903: `Microsoft.AspNetCore.Mvc.NewtonsoftJson` 10.0.13 (GHSA-ffhp-5cmr-mj35) and `Microsoft.Bcl.Cryptography` 10.0.2 (GHSA-jhxf-6qff-p2jg) |
| Unit tests | `dotnet test DEFRA.BankHolidays.sln -c Release --no-build` | 73 total: 73 passed, 0 failed, 0 skipped (18 s) |
| Web image | `docker build --target production -t bank-holidays:<version> --build-arg BUILD_VERSION=<version> --build-arg VCS_REF=$(git rev-parse HEAD) --build-arg BUILD_DATE=$(Get-Date -AsUTC -Format s)Z -f Dockerfile .` | **Not completed.** The build stopped at `dotnet restore` inside the container with NU1301 (SSL handshake failure reaching `api.nuget.org`). The Dockerfile maps the three build arguments to `org.opencontainers.image.version`, `revision` and `created` |
| Job image | Same arguments with `-f Dockerfile.job` | **Not built**, for the same reason |

Skipped tests: none.

## Smoke tests (criteria 4 and 5)

Run on the development machine, against the Release build of the delivered commit started with
`dotnet run -c Release --no-build` in the Development environment on a loopback port, with the disposable SQL Server.

| # | Smoke test | Result | Evidence |
|---|---|---|---|
| S1 | Database migration | Passed | `--migrate` printed "Migrations applied." and exited 0 |
| S2 | Migration script generation | Passed | `--script <file>` wrote a 4.4 KB T-SQL script and exited 0 |
| S3 | Liveness check | Passed | `GET /health/live` returned 200 |
| S4 | Readiness check | Passed | `GET /health/ready` returned 200 with the database present |
| S5 | Empty store | Passed | `GET /api/values` returned 204 before any refresh |
| S6 | Refresh from the real feed | Passed | `POST /Home/Update` returned 200 after fetching `https://www.gov.uk/bank-holidays.json` (anonymous writes are allowed in Development only) |
| S7 | Primary function: is it a bank holiday | Passed | `GET /api/values?date=2026-12-25` returned true; `date=2026-12-24` returned false |
| S8 | Primary function: working days in a range | Passed | `GET /api/values?start=2026-12-21&end=2026-12-29` returned 4 |
| S9 | Legacy route used by the consumer | Passed | `GET /api/Values/workingdays?...` returned 4 for the same range |
| S10 | Response shape | Passed | `application/json; charset=utf-8`, with the properties `england-and-wales`, `Scotland` and `northern-ireland` |
| S11 | Home page and API documentation | Passed | `GET /` returned HTML 200; `GET /swagger/v1/swagger.json` returned 200 |
| S12 | Refresh job against the running app | Passed | `BankHolidaysUpdateConsoleApp` with `BANKHOLIDAYS_UPDATE_URL=http://127.0.0.1:...` and `BANKHOLIDAYS_ALLOW_HTTP=true` logged "HTTP 200 in 1312 ms" and exited 0 |
| S13 | Job refuses an http URL | Passed | Without `BANKHOLIDAYS_ALLOW_HTTP` the job exited 2 with "must use https" |
| S14 | Job refuses missing configuration | Passed | Without `BANKHOLIDAYS_UPDATE_URL` the job exited 2 |

What these runs did not prove:

- Entra token validation: a write with a real bearer token carrying the `BankHolidays.Refresh` role, and rejection of an unauthenticated write outside Development.
- Azure SQL with managed-identity authentication, Key Vault and Application Insights.
- The Azure Container Apps job schedule, and the job image.
- Latency or load behaviour.

## Not run here

- The container image builds (see above).
- Any call to real Microsoft Entra ID, Azure SQL, Key Vault or Application Insights.
- The Bicep infrastructure and the Entra registration scripts.

These are carried to [integrations.md](./integrations.md) and [known-limitations.md](./known-limitations.md).
