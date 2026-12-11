# Accessibility assessment

WCAG 2.2 Level AA assessment of DEFRA Bank Holidays.

**Result: does not conform to WCAG 2.2 Level AA.** 51 of 55 criteria met (93%): 31 pass, 20 not applicable, 4 fail,
0 not tested. The percentage is a progress measure; conformance is all or nothing.

- Scope: 7 page states of the web app, scanned on a Development host (desktop and 320 px mobile configs in `tests/Accessibility`).
- Tools: axe-core 4.14.1 in Edge, plus keyboard, focus, reflow, zoom and text-spacing checks.
- Report: [wcag-2.2-report.html](./wcag-2.2-report.html); data in `wcag-2.2-summary.json` and `wcag-assessment.json`.

| Issue | Criterion | Problem |
|---|---|---|
| BH-01 | 4.1.2 | The mobile menu button has no accessible name |
| BH-02 | 3.1.1 | `<html>` has no `lang` attribute |
| BH-03 | 1.4.11 | Weak focus indicator on the mobile menu button |
| BH-04 | 2.4.4 | Ambiguous "Details" link text |

Outside the team's control: the Swagger UI documentation page (third-party; 4 failures, reported separately).

Not performed: screen-reader and voice-control testing. Independent testing remains with Defra and Atos.
