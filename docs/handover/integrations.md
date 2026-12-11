# Integrations

One row per dependency, found in code and configuration. A person confirms the list and the owners.

| # | Dependency | Used for | Configuration | Tested here | Downstream test needed |
|---|---|---|---|---|---|
| I1 | gov.uk bank holidays feed | Source of the holiday data, fetched on refresh | `BankHolidays:SourceUrl` (`https://www.gov.uk/bank-holidays.json`), `SourceTimeoutSeconds` (30) | Yes: a real refresh succeeded | Egress from the Azure environment to gov.uk |
| I2 | SQL Server / Azure SQL | Stores the holidays (EF Core, retry strategy) | `ConnectionStrings:HolidayContext` (required), `ApplyMigrationsOnStartup`; `--migrate` and `--script` entry points | Yes, against SQL Server 2022 with SQL authentication | Managed-identity access with `infra/Grant-DatabaseAccess.sql`; databases created by the old EF6 model need `Database/002_EfCoreBaseline.sql` first |
| I3 | Microsoft Entra ID | Validates bearer tokens for `POST /Home/Update` and `/Home/Refresh` (role `BankHolidays.Refresh`) | `AzureAd:Instance`, `TenantId`, `ClientId`, `Audience`; app registration script in `infra/entra` | No | Yes: a write with a real token, and a rejected anonymous write |
| I4 | Azure Key Vault | Optional configuration source | `KeyVault:Uri` | No | Yes, with the app identity granted secret access |
| I5 | Application Insights | Telemetry | `ApplicationInsights:ConnectionString` or `APPLICATIONINSIGHTS_CONNECTION_STRING` | No | Yes |
| I6 | Refresh job (Azure Container Apps job) | Scheduled call to the app's update endpoint | `BANKHOLIDAYS_UPDATE_URL` (https required), `BANKHOLIDAYS_TOKEN_SCOPE`, `AZURE_CLIENT_ID`, `BANKHOLIDAYS_ALLOW_HTTP`, `BANKHOLIDAYS_UPDATE_TIMEOUT_SECONDS` (300); exit codes 0, 1, 2 | Partly: run against the local app over http; configuration errors checked | Yes: managed-identity token and the schedule in Azure |
| I7 | Consumer `rpa-inspections-workbench` | Calls the working-days endpoint | `HolidayService:WorkingDaysUrl` in the consumer; contract in [Consumer-Handoff](../Consumer-Handoff.md) | The legacy route was called directly | Yes: the consumer against the deployed API |
| I8 | Parent images | Runtime and build | `defradigital/dotnetcore` and `defradigital/dotnetcore-development` | Not pulled by a completed build | Yes: image build where NuGet is reachable |
