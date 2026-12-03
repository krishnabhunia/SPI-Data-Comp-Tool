# Changelog

## Next version (not released yet)

### New

- Settings now has two tabs, **Update** and **Downgrade**, instead of one Updates list. Update shows only newer versions (filters All, New Release, Beta Updates); Downgrade shows only older ones (All Older Version, Old Beta Version, Old Release Version). The newest release in the list is selected for you. A release update installs straight away; a beta update and every downgrade ask first. <!-- closes: #125 -->

### Fixed

- Added optional public-trust Authenticode signing and verification for future Windows portable, installed application, setup and uninstall executables. Enabled signing fails closed; unsigned builds are explicitly identified. A real certificate and protected CI provider/runner setup are still required. Signing does not guarantee SmartScreen reputation or suppress every warning. <!-- closes: #113 -->

### Changed

- Export › From a workbook now lists every sheet with its column and row counts and a header row choice, finds and orders columns, keeps all rows, the top N rows or the top N % (rounded up), previews the first 5 rows, and saves to a new workbook with or without the cell formatting. Formulas are saved as values and the source workbook is never changed. <!-- closes: #127 -->
- Validate the exact signing handoff and final updater-compatible package, run Windows rejection tests, and compute download hashes after signing. Existing releases remain unchanged.
- Reconcile the certificate-store pipeline with the SSL.com backend merged in PR #115. Only one signing backend handles a release; status reports its actual coverage and selected-backend failures block publication.
- Preserve the unsigned MSIX submission package added in PR #118 through signing handoff and publication. Its bytes are hash-bound and it stays outside the portable updater ZIP; EXE signing does not imply Microsoft Store certification.
