# Tallix

Tallix (called *SPI Data Comparison Tool* up to v4.x) is a generic Windows Forms (.NET Framework 4.8) desktop utility for database and Excel comparison, workbook audits and data exports. It works against Oracle and SQL Server and opens every Excel-type file: `.xlsx`, `.xlsm`, `.xltx`, `.xltm`, `.xls`, `.xlsb`, `.csv`, `.tsv` and `.txt`.

| SrNo. | What kept the old name | Why |
|---|---|---|
| 1 | The repository, the solution and project folders, the installed exe (`SPI Data Comp Tool.exe`) and the release files (`SPI_Data_Comp_Tool_<version>…`) | Copies that are already installed find their updates by these names |
| 2 | The settings folders under `%AppData%` and `%LocalAppData%` | Themes, update choices, profiles and logs stay where they are |

Windows releases remain unsigned until a public-trust certificate and secure CI signing provider are configured. See [Windows publisher signing and required setup](docs/WINDOWS_SIGNING.md); signatures cannot guarantee SmartScreen reputation.

The main window's left rail lists 5 tasks in three groups: **Comparison** (Compare databases, Compare workbooks), **Data & Reports** (Export) and **Settings**. Compare databases (One table / A list of tables), Compare workbooks (Values / Values and formatting / Identical?, for One pair / Two folders) and Export (From a database / From a workbook) choose their workflow with a mode bar. Switching tasks or modes preserves each page's inputs and results. The SQL Scripts workspace and both its generation/execution forms have been removed, and so has the Merge logs task. Database comparison and database-to-Excel export remain available.

The earlier Analysis & Migration and Pre-merge Checks workspaces, their task forms and their dedicated supporting code also remain removed. The application before that retirement is preserved in [release v2.16.0](https://github.com/krishnabhunia/SPI-Data-Comp-Tool/releases/tag/v2.16.0).

The existing **Ocean**, **Berry**, **Forest** and **Midnight** colour themes remain available. Choose one on the Settings preferences task's **General** tab; the home tiles, workspaces and loaded pages change colour immediately, without reopening the tasks. Ocean is the default; Midnight is the dark theme.

**Compare workbooks › Values and formatting** (Excel Sheet Audit) is a separate native C# form for two selected worksheets: optional single/composite keys, case-insensitive column-name matching, exact typed values, headers, formatting and layout. It exports exactly two sheets: **Summary** and **Data Differences**. The original value comparison (**Compare workbooks › Values**) is unchanged. See the [audit guide](docs/EXCEL_SHEET_AUDIT.md) for validation, scope and resource limits.

**Compare workbooks › Identical?** (Workbook identity check) answers one question: are two workbooks identical? It compares every sheet (or one chosen sheet) by row position or by an optional primary key, lists the 18 checks on screen and writes a five-sheet report: **Summary**, **Headers**, **Data Differences**, **Format Differences** and **Layout & Other**. See the [identity check guide](docs/WORKBOOK_IDENTITY_CHECK.md).

| SrNo. | Topic | Where |
|---|---|---|
| 1 | Architecture, feature inventory, diagrams, setup, testing, limitations | [docs/PROJECT_GUIDE.md](docs/PROJECT_GUIDE.md) |
| 2 | Connection-profile template (no real servers or passwords) | `SPI Data Comp Tool/UserProfile/userProfile.example.json` |
| 3 | App icon and pictures (original, regenerate with `python tools/make_app_images.py`) | `SPI Data Comp Tool/app.ico`, `SPI Data Comp Tool/Resources/*.png` |
| 4 | CI build: one zip per release with `portable/` (one exe), `windows-x64/` (setup), `windows-msi/` (per-user MSI) and `microsoft-store/` (MSIX); libraries embedded | `.github/workflows/build.yml` → the release page has only `SPI_Data_Comp_Tool_<version>.zip` (also the Actions artifact `SPI_Data_Comp_Tool_<version>`) |
| 5 | In-app normal/beta updates, version selection and recovery | [docs/UPDATING.md](docs/UPDATING.md) |
| 6 | Current workspace/task map, independent sessions and retirement boundary | [docs/WORKSPACES.md](docs/WORKSPACES.md) |
| 7 | Separate Excel Sheet Audit: Design A, key mappings, two-sheet report and limits | [docs/EXCEL_SHEET_AUDIT.md](docs/EXCEL_SHEET_AUDIT.md) |
| 8 | Workbook identity check: are two workbooks identical? Inputs, the five-sheet report and limits | [docs/WORKBOOK_IDENTITY_CHECK.md](docs/WORKBOOK_IDENTITY_CHECK.md) |
| 9 | Open-issue evidence, remaining acceptance and framework migration plan | [docs/ISSUE_AUDIT.md](docs/ISSUE_AUDIT.md), [docs/FRAMEWORK_MIGRATION.md](docs/FRAMEWORK_MIGRATION.md) |
| 10 | Code signing: why Windows says "Unknown publisher", what the build signs and the owner's one-time set-up | [docs/CODE_SIGNING.md](docs/CODE_SIGNING.md) |
| 11 | Microsoft Store package (MSIX): no SmartScreen warning for Store installs, one-time Partner Center setup | [docs/MICROSOFT_STORE.md](docs/MICROSOFT_STORE.md) |

## Quick start

1. Open `SPI Data Comp Tool.sln` in Visual Studio (with the **.NET desktop development** workload) and restore NuGet packages.
2. Build `Release | Any CPU` and run. The main window opens ready to use; there is no login screen (since 2.2.0).
3. Create your own connection profile from **Settings > Connection profiles** (or copy `userProfile.example.json` to `userProfile.json` and fill it in). `userProfile.json` is git-ignored — never commit it.
4. Choose a task in the left rail of the main window — the rail is the only way to open a task (no menu bar, no home tiles). Reopening a task returns to its existing page. For supported tasks, **New session** opens a second, independent copy in its own window.
5. Optionally choose **Settings > Preferences, rules & updates > General > Colour theme**. The choice applies live and is remembered outside the installation folder when saving succeeds.
6. Open **Settings > Preferences, rules & updates > Updates** (the only place updates are offered; **About** is the tab next to it) to check published normal/beta releases. Select a version, download it, then explicitly confirm installation and restart. Close data workspaces and the Connection profiles task first. Older builds without this page need one manual upgrade first.
