# Operator guide: Azure Container Apps

For teams deploying and supporting DEFRA Bank Holidays on Azure Container Apps (ACA). Use the README for
[build and test](../README.md#build-and-test) and [containerisation](../README.md#containerisation), and the
[developer guide](./developer-guide.md) for implementation details. Configuration, migrations, refresh behaviour and
Entra rules are in [Operations Notes](./Operations-Notes.md); the API contract for callers is in
[Consumer Hand-off](./Consumer-Handoff.md); running the service locally is in the
[Local Testing Guide](./Local-Testing-Guide.md). Infrastructure detail and deployment order are in
[infra/README.md](../infra/README.md). This guide does not repeat them.

**Status:** the Bicep templates, Entra scripts, container images, managed-identity SQL access, Entra token validation
and the scheduled job have not been deployed or validated in Azure from this repository (see
[Not verified](#not-verified)). This is a runbook for the receiving team's deployment and acceptance, not a claim
that the environment, alerts or recovery procedures already exist.

## Azure topology

Defined in `infra/main.bicep` (foundation, deployed first; no application starts) and `infra/app.bicep`
(application and job). Names derive from `<prefix>-<environmentName>` (the "stem").

| Component | Name or setting | Source |
|---|---|---|
| Web app | Container App `<stem>-app`, container `api`, image `<acr>/<imageRepository>@<imageDigest>`, single-revision mode, target port 8080, insecure (plain HTTP) connections not allowed, user-assigned identity `<stem>-id`. | `app.bicep` |
| Refresh job | Container Apps job `<stem>-refresh`, schedule trigger, container `refresh`, 0.25 CPU / 0.5 Gi, parallelism 1, replica completion 1, replica timeout 600 s, no retries, identity `<stem>-job-id`. | `app.bicep` |
| Environment | Internal Container Apps environment `<stem>-env` with public network access disabled; private DNS for its default domain. | `main.bicep` |
| Database | Azure SQL server and database (serverless, Entra-only authentication, private endpoint, no public access). | `main.bicep` |
| Registry | ACR with public network access disabled; `AcrPull` for both identities. | `main.bicep` |
| Key Vault | RBAC vault, private endpoint; `<stem>-id` holds Key Vault Secrets User. It holds no secrets by default. | `main.bicep` |
| Monitoring | Application Insights, Log Analytics and Azure Monitor private link; `<stem>-id` publishes metrics. | `main.bicep` |
| Identities | `<stem>-id`: app runtime (SQL, Key Vault, ACR, telemetry). `<stem>-job-id`: job only; `AcrPull` and the `BankHolidays.Refresh` app role, no SQL, Key Vault or telemetry access. | `main.bicep` |

Ingress is "external" to the app environment but the environment itself is internal, so the home page, Swagger and
the API are reachable only from connected private networks. Consumers must reach that private address.

The app runs on the Consumption workload profile with `maxReplicas` bounded by the parameter file. The refresh
guard and the anonymous manual-refresh antiforgery keys are per instance, so keep `maxReplicas` at 1 until the app is
changed ([infra/README.md](../infra/README.md#known-limits-and-decisions-for-the-owner)). Never schedule the refresh
per replica.

## Required configuration names (no secrets)

The full table is in [Operations Notes](./Operations-Notes.md#configuration). The Bicep supplies these to the app:

| Name | Purpose |
|---|---|
| `ConnectionStrings__HolidayContext` | Passwordless SQL connection string using `Authentication=Active Directory Managed Identity` and the identity's client ID as `User Id`, `Encrypt=True`. |
| `AzureAd__Instance`, `AzureAd__TenantId`, `AzureAd__ClientId` | Entra token validation. TenantId and ClientId are required outside Development or the app does not start. `AzureAd__Audience` is optional and not set by the Bicep. |
| `BankHolidays__SourceUrl`, `BankHolidays__SourceTimeoutSeconds` | Feed read on refresh (https required by `app.bicep`; timeout 1 to 300 s). |
| `KeyVault__Uri` | Key Vault used as a configuration source. |
| `AZURE_CLIENT_ID` | Selects the user-assigned identity for `DefaultAzureCredential`. |
| `APPLICATIONINSIGHTS_CONNECTION_STRING` | Telemetry. |
| `OTEL_SERVICE_NAME` | Set to `bank-holidays`; not verified against a live resource. |
| `ApplyMigrationsOnStartup` | Forced to `false`. |
| `AllowedHosts` | Set to the app's host name. |
| `ASPNETCORE_ENVIRONMENT`, `ASPNETCORE_HTTP_PORTS` | `Production` and `8080`. |

The refresh job receives:

| Name | Purpose |
|---|---|
| `BANKHOLIDAYS_UPDATE_URL` | `https://<app fqdn>/Home/Update`. |
| `BANKHOLIDAYS_TOKEN_SCOPE` | `api://<entraClientId>/.default`. |
| `AZURE_CLIENT_ID` | Client ID of `<stem>-job-id`. |

Optional job variables: `BANKHOLIDAYS_UPDATE_TIMEOUT_SECONDS` (default 300) and `BANKHOLIDAYS_ALLOW_HTTP` (local
testing only). Parameter files `infra/main.parameters.example.json` and `infra/app.parameters.example.json` are
deliberately incomplete (`null` = unknown); keep the filled-in copies outside Git.

## Entra registration and roles

Done by the tenant or identity owner, signed in with `az login`. Both scripts print a plan unless `-Apply` is given.

1. `infra/entra/New-BankHolidaysEntraRegistration.ps1 -DisplayName '<name>' -Apply` creates a single-tenant API
   registration with no redirect URI, no client secret, the identifier URI `api://<client id>`, a service principal
   and the app role `BankHolidays.Refresh` (allowed member types `Application` and `User`). It prints the tenant and
   client IDs to use as `entraTenantId` and `entraClientId`.
2. `infra/entra/Grant-BankHolidaysRole.ps1 -BankHolidaysClientId <app id> -ConsumerServicePrincipalObjectId <id> -Apply`
   assigns the role to the refresh job's identity. Use the foundation output `jobIdentityPrincipalId` (the object ID,
   not the client ID). It calls Microsoft Graph through `az rest` and does nothing if the assignment already exists.
   Do this before the first scheduled run; otherwise the call returns 403.
3. Assign operators (users or groups) to the role in the portal (Enterprise applications). The role value must stay
   `BankHolidays.Refresh`; it is a constant in the code.

Verify without changing anything: `POST /Home/Update` with no token must return 401 or 403 outside Development.

## Managed identity and database access

- The runtime identity `<stem>-id` must not be the SQL administrator (SQL authentication is disabled; the Entra admin is
  set by `sqlAdminName`, `sqlAdminObjectId` and `sqlAdminPrincipalType`).
- As the SQL Entra administrator, from an approved private-network path, connect to the `DEFRA.BankHolidays` database
  and run `infra/Grant-DatabaseAccess.sql` after replacing the placeholder with the foundation output
  `managedIdentityName`. It creates a contained user `FROM EXTERNAL PROVIDER` and adds it to `db_datareader` and
  `db_datawriter` only, then lists the roles for verification. Do not add `db_owner` or `db_ddladmin`.
- Create the schema with an administrative identity: `dotnet DEFRA.BankHolidays.dll --migrate`, or `--script <file>`
  and apply it. For a database created by the former EF6 model, run `Database/002_EfCoreBaseline.sql` once first
  (never on a new, empty database). Run it once per deployment.
- The job identity needs no SQL access.

## Health

| Path | Meaning | Probe in `app.bicep` |
|---|---|---|
| `/health/live` | Process is running. | Liveness: initial delay 10 s, period 10 s, timeout 3 s, 3 failures. |
| `/health/ready` | Database reachable (`SELECT 1`, 5 s command timeout); `503` otherwise, with no detail in the response. | Readiness: initial delay 10 s, period 10 s, timeout 5 s, 3 failures. |

The probes send a `Host` header equal to the app host name because `AllowedHosts` is set to it. A `503` on readiness
usually means a missing database user, DNS or network path; the reason is in the logs. Cold-start latency has not been
measured under Azure.

## Building and publishing images

Run from the repository root (the build context). Build both images and push them to the foundation ACR; the
Bicep references them by immutable `sha256:` digest (`imageDigest`, `jobImageDigest`), not by tag.

```powershell
$version = '<version>'
$ref     = git rev-parse HEAD
$date    = (Get-Date -AsUTC -Format s) + 'Z'

docker build --target production -t <acr>/<repo>:$version `
  --build-arg BUILD_VERSION=$version --build-arg VCS_REF=$ref --build-arg BUILD_DATE=$date -f Dockerfile .

docker build -t <acr>/<job-repo>:$version `
  --build-arg BUILD_VERSION=$version --build-arg VCS_REF=$ref --build-arg BUILD_DATE=$date -f Dockerfile.job .
```

`BUILD_VERSION`, `VCS_REF` and `BUILD_DATE` default to `unversioned`, `unknown` and `unknown`; they become the image
labels `org.opencontainers.image.version`, `revision` and `created`. Check them with `docker inspect` after a build.
The web image runs as the non-root `dotnet` user with write permission removed and listens on 8080 (`PORT`). Neither
image build has been completed (see [Not verified](#not-verified)).

## Deployment order

The authoritative steps are in [infra/README.md](../infra/README.md#deployment-order). In outline: foundation
(`main.bicep`), then from an approved private path build and push both images, run the Entra scripts, run
`Grant-DatabaseAccess.sql`, apply the schema, then deploy `app.bicep` with the image digests and Entra IDs.

## The refresh job

- The schedule is the required `refreshCronExpression` parameter, a five-field cron expression evaluated in **UTC**
  with no daylight-saving adjustment. Change it in the parameter file and redeploy `app.bicep`;
  `az containerapp job update --cron-expression` also works, but the next deployment reverts it unless the parameter
  file is updated too. A scheduled job has no pause flag.
- Starting a one-off run needs the Container Apps Jobs Operator role; anyone who can start the job can act as its
  identity, so keep that role limited.
- Exit codes: `0` success (HTTP 200), `1` failure (other status, timeout of 300 s by default, cancellation, request or
  token failure), `2` configuration error. The replica timeout is 600 s and there are no retries; a failed run waits
  for the next schedule.
- Read the job execution's console logs in Log Analytics or the portal: the job writes the target URL and outcome. A
  timeout or cancellation means the server-side result is unknown; check the app logs and data.

## Validating the templates

```powershell
.\infra\Test-Templates.ps1 -BicepPath "$env:USERPROFILE\.azure\bin\bicep.exe"
.\infra\Test-Templates.ps1 -BicepPath 'C:\tools\bicep.exe' `
  -FoundationParameters 'C:\private\bank-holidays\foundation.parameters.json' `
  -ApplicationParameters 'C:\private\bank-holidays\application.parameters.json'
```

It compiles the templates, runs negative tests and validates parameter files; it makes no Azure calls. `az deployment
group what-if` before each `create` is still required.

## Release acceptance checklist

- [ ] Foundation deployed; outputs recorded (`managedIdentityName`, `jobIdentityPrincipalId`, registry name, SQL host).
- [ ] Both images built with `BUILD_VERSION`, `VCS_REF` and `BUILD_DATE`, pushed, and their digests recorded.
- [ ] Entra registration created; job identity assigned `BankHolidays.Refresh`; operators assigned.
- [ ] `Grant-DatabaseAccess.sql` run; the verification query lists exactly `db_datareader` and `db_datawriter`.
- [ ] Schema applied (`--migrate` or the generated script); baseline script run first only for former EF6 databases.
- [ ] `app.bicep` deployed; the revision is healthy.
- [ ] `GET /health/live` returns 200 and `GET /health/ready` returns 200 from a connected private network.
- [ ] Anonymous `GET /api/values` returns the expected result (`204` before the first refresh, JSON after).
- [ ] `GET /api/values?date=...` and `?start=...&end=...` return the expected values; the legacy
      `/api/Values/workingdays?...` route behaves the same.
- [ ] `POST /Home/Update` without a token returns 401 or 403.
- [ ] A manual run of the refresh job exits 0, and the data changes (single copy of the data, not accumulating rows).
- [ ] The cron schedule is correct for UTC.
- [ ] Application Insights receives telemetry; no secrets appear in configuration or logs.
- [ ] The consumer `rpa-inspections-workbench` is updated to the new base address (outside this repository).

## Troubleshooting

| Symptom | Likely cause and action |
|---|---|
| App will not start: "Connection string 'HolidayContext' is not configured" | `ConnectionStrings__HolidayContext` is missing. |
| App will not start: "Microsoft Entra ID is not configured" | `AzureAd__TenantId` or `AzureAd__ClientId` is empty. Anonymous writes are honoured only in Development. |
| App will not start with a validation message about `BankHolidays` | `SourceUrl` is not an absolute http(s) URL or the timeout is not above zero. |
| Start-up error that `KeyVault:Uri` must be an absolute https URL | Correct `KeyVault__Uri`; leave it empty to disable Key Vault. |
| Readiness returns 503 | Database unreachable: check the contained database user, SQL private DNS, the managed identity client ID in the connection string, and the logs. |
| Data calls fail with `Invalid object name` | The schema has not been applied. The app never creates it. |
| Job exits 1 with HTTP 401 or 403 | The job identity lacks `BankHolidays.Refresh`, or `entraClientId` / `BANKHOLIDAYS_TOKEN_SCOPE` do not match the registration. |
| Job exits 1 with a redirect status | Redirects are treated as failures; check the update URL and ingress. |
| Job exits 1 with HTTP 502 | The gov.uk feed is unreachable or returned invalid data. If a firewall, UDR or NAT is added, allow outbound 443 to `www.gov.uk`. |
| Job exits 1 with HTTP 409 | A refresh was already running. |
| Job exits 1 with HTTP 500 | A save failure; read the app logs (details are not returned). |
| Job exits 2 | `BANKHOLIDAYS_UPDATE_URL` missing or not https, or an invalid timeout. |
| Home-page Refresh button fails with 400 | Antiforgery validation failed; with more than one replica, keys are not shared (see topology). |
| Telemetry rejected | Application Insights local authentication must stay enabled while the app does not authenticate telemetry. |
| Pending or odd schema state on an old database | Run `Database/002_EfCoreBaseline.sql` once, or take a backup first; the first refresh also removes rows left by earlier refreshes. |

Local failures (ports, LocalDB, certificates) are in the [Local Testing Guide](./Local-Testing-Guide.md#troubleshooting).

## Not verified

From [validation](./handover/validation.md), [known-limitations](./handover/known-limitations.md) and
[integrations](./handover/integrations.md):

- Container image builds (web and job): `dotnet restore` could not reach `api.nuget.org` (NU1301); the root-level
  `build3.log` and `build4.log` show the same failure.
- Bicep deployment, quota, policy, what-if, regional availability and cost; the Entra scripts in a tenant.
- Entra token validation with a real token, and rejection of an unauthenticated write outside Development.
- Azure SQL with managed identity; SQL private DNS resolution; Key Vault; Application Insights; role name
  `OTEL_SERVICE_NAME`.
- The ACA job schedule, its managed-identity token and the job image.
- Cold-start latency, load, and behaviour with more than one replica.
- Egress to `www.gov.uk` from the Azure environment.
- Screen-reader and voice-control testing; four WCAG 2.2 AA criteria fail (see [accessibility](./accessibility/README.md)).
- The consumer's behaviour against the deployed API.
