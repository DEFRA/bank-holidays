# Known limitations

What is open, with origin, impact and proposed disposition.

| # | Limitation | Origin | Impact | Disposition |
|---|---|---|---|---|
| L1 | The web and job container images were not built here: `dotnet restore` in the container could not reach `api.nuget.org` (NU1301, SSL handshake). | Environment | The Dockerfiles and labels are untested end to end. | Build both images where NuGet is reachable, using the commands in [validation.md](./validation.md). |
| L2 | Build warnings NU1903: `Microsoft.AspNetCore.Mvc.NewtonsoftJson` 10.0.13 (GHSA-ffhp-5cmr-mj35) and `Microsoft.Bcl.Cryptography` 10.0.2 (GHSA-jhxf-6qff-p2jg). | Modernization | Known advisories in dependencies. | Update to patched versions when released; the project owner decides. |
| L3 | The README says the data is stored "through Entity Framework 6", and the [Local-Testing-Guide](../Local-Testing-Guide.md) says 68 tests. The code uses EF Core and there are 73 tests. | Modernization | Misleading documentation. | Correct both documents. |
| L4 | A refresh with a real Entra token, and rejection of an unauthenticated write outside Development, were not exercised. | Environment | Write authorization is unproven end to end. | Test in a downstream environment with the app registration. |
| L5 | The Azure Container Apps refresh job, its schedule and its managed identity were not run; the infrastructure was not deployed or validated. | Environment | Scheduled refresh is unproven in Azure. | Deploy [infra](../../infra/README.md) and run the job. |
| L6 | WCAG 2.2 AA: 4 failing criteria (BH-01 mobile menu button has no accessible name, BH-02 `<html>` has no `lang`, BH-03 weak focus indicator on the mobile menu button, BH-04 ambiguous "Details" link) and the Swagger UI documentation page, which belongs to a third party and has 4 failures. See [accessibility](../accessibility/README.md). | Modernization (BH-01 to BH-04) | Barriers for keyboard, screen-reader and low-vision users. | Fix BH-01 to BH-04; the owner decides on Swagger UI. |
| L7 | No screen-reader or voice-control testing was performed. | Environment | Accessibility results are automated plus manual inspection only. | Independent accessibility testing by Defra and Atos. |
| L8 | Cold-start latency and load behaviour were not measured. | Environment | Unknown for a scheduled, scale-to-zero deployment. | Measure in the Azure environment. |
