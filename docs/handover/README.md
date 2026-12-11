# Handover package: DEFRA Bank Holidays

This folder is the evidence for the agreed Definition of Done (DoD). The DoD is scoped ("where technically feasible",
"available", "preliminary"), and each status is measured against its wording. What is beyond the development
environment, or belongs to a downstream team, is listed as an open item rather than left out.

Status values: `Met`, `Met, with open items`, `Not met`.

| # | Criterion | Status | Evidence and notes | Open items |
|---|---|---|---|---|
| 1 | Code modernization | Met | Repository `DEFRA/bank-holidays`, branch `02-cloud-readiness`. ASP.NET Core Razor Pages and API on .NET 10 with EF Core on SQL Server, Microsoft Entra token validation for refresh calls, Key Vault and Application Insights configuration, a refresh console job, Bicep infrastructure in [infra](../../infra/README.md) and Defra-standard Dockerfiles for the web app and the job. Run and configure guide: [README](../../README.md). Consumer guide: [Consumer-Handoff](../Consumer-Handoff.md). | None |
| 2 | Build validation | Met, with open items | Release build of `DEFRA.BankHolidays.sln` succeeded with 0 errors and 8 warnings (NU1903 advisories). The container image builds could not be completed in the development environment because the container could not reach the NuGet feed. See [validation.md](./validation.md). The DoD says "compiles and builds successfully"; the code compiles and builds, the image builds are open. | Image builds (L1); NU1903 advisories (L2) |
| 3 | Unit testing | Met | 73 tests: 73 passed, 0 failed, 0 skipped. See [validation.md](./validation.md). | None |
| 4 | Functional validation | Met, with open items | Fourteen smoke tests ran against the real application and a real SQL Server (S1 to S14) and passed. The primary function, answering whether a date is a bank holiday and counting working days, was shown with data from a real refresh of the live gov.uk feed, and the refresh job ran against the app. Entra-authenticated writes and scheduled job runs in Azure were not exercised (L4, L5). DoD qualifier relied on: "agreed critical functionality" validated "where technically feasible". See [validation.md](./validation.md). | Entra-authenticated refresh (L4); ACA job schedule (L5) |
| 5 | System validation | Met | The application was started in the Development environment from the Release build, applied its migration to a real SQL Server, refreshed from the real feed and answered API requests. DoD qualifier relied on: "within the available development environment" and "preliminary". See [validation.md](./validation.md). | None |
| 6 | Dependencies and integrations | Met, with open items | Seven dependencies are documented in [integrations.md](./integrations.md). Entra ID, Azure SQL managed identity, Key Vault, Application Insights and the consumer need a downstream environment. DoD qualifier relied on: "Integrations requiring downstream environments or third-party systems are documented for Atos testing". | Downstream tests in [integrations.md](./integrations.md) |
| 7 | Accessibility | Met, with open items | WCAG 2.2 AA assessment of 7 page states, delivered in [docs/accessibility](../accessibility/README.md): does not conform, 51 of 55 criteria met (93%). The percentage is a progress measure; conformance is all or nothing. Known gaps are 4 failing criteria and the Swagger UI page (L6). Independent testing remains with Defra and Atos (DoD wording). | 4 failing criteria (L6); independent accessibility testing |
| 8 | Defect handling | Met, with open items | See [known-limitations.md](./known-limitations.md). | Items L1 to L8 in known-limitations.md |
| 9 | Handover package | Met | This folder, plus the [README](../../README.md), the [consumer guide](../Consumer-Handoff.md), the [operations notes](../Operations-Notes.md), the [local testing guide](../Local-Testing-Guide.md), the [assessment report](../Report_20261006091020.md), the [infrastructure guide](../../infra/README.md) and the [accessibility summary](../accessibility/README.md). | None |
| 10 | Version identification | Met | The delivered code is the commit at the tip of branch `02-cloud-readiness`; its SHA is given in the handover message. The build command that stamps the commit into the image labels is in [validation.md](./validation.md). | None |

## How to read this package

1. Start with this table, then [validation.md](./validation.md) for what was run.
2. Use [integrations.md](./integrations.md) as the test list for downstream environments.
3. Use [known-limitations.md](./known-limitations.md) for what is open and who owns it.
