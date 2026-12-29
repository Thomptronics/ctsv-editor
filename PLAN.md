# CTSV Editor — Plan

A fast, native Windows app for viewing and editing CSV and TSV files.

## Goals
- Open large delimited files (100 MB+, millions of rows) quickly and scroll smoothly.
- Edit cells and rows safely, with full undo/redo.
- Save faithfully: change nothing the user didn't edit (encoding, line endings, quoting), except where a requirement below says otherwise.
- Feel like a normal Windows app: tabs, keyboard shortcuts, file associations, dark/light theme.

## Requirements

### Files and loading
- **R1. Only `.csv` and `.tsv` files.** The Open dialog filters to these two extensions. Drag-and-drop and the command line refuse any other extension with a clear message. The extension sets the delimiter: `.csv` uses commas, `.tsv` uses tabs.
- **R2. Inconsistent rows: warn, then repair.** If some rows have more or fewer columns than others:
  - Show a warning when the file loads that lists the problem rows (row number, and how many columns each has versus the expected count). If the list is long, show the first ~50 and let the user copy the full list.
  - Repair the data by padding short rows with empty cells so every row has the same number of columns. That number is the widest row's column count, so no data is lost from long rows.
  - Padded cells are marked as edits, so the file shows unsaved changes and saving writes the padded rows.

### Display
- **R3. Spreadsheet-style grid**, with row numbers, gridlines, and resizable columns.
- **R3a. First row = column titles.** The file's first row is always shown as the column titles, styled differently from the data, and row numbering starts at the first data row.
  - Titles can be edited like cells (double-click or F2), and the edit can be undone.
  - The title row can't be selected as a data row, deleted, or dragged (R7), and data rows can't be dragged above it.
  - On save and conversion the title row is written first, following the same quoting rules as every other row (R9–R11).
  - If the title row has fewer cells than the widest row, R2 pads it too, leaving the new titles blank.
- **R4. Freeze panes.** View-menu toggles (and toolbar buttons) for **Freeze top row** and **Freeze first column**, usable on their own or together. Frozen parts stay in place while the rest scrolls. This is a view setting only and is never saved into the file.
  - "Top row" means the column-title row (R3a). It is frozen by default, and turning the freeze off lets the titles scroll away with the data.

### Editing
- **R5. Plain text only.** Cells hold plain text. No bold, italic, underline, bullets, colors or any other formatting, anywhere in the UI. Pasting from rich sources (Excel, Word, web pages) uses only the plain text.
- **R6. Edit individual cells.**
- **R7. Row operations:**
  - **Select an entire row** by clicking its row number (Shift/Ctrl+click for several rows).
  - **Delete the selected row(s)** with the Delete Row command, the context menu, or Ctrl+−.
  - **Reorder rows by dragging** a row number up or down. A drop indicator shows where it will land, and the grid scrolls automatically near its top and bottom edges.
  - Each of these can be undone.
  - These apply to data rows only, not the column-title row (R3a).

### Save As and format conversion
- **R8. Save As can change the format** as well as the filename: a *Save as type* choice of CSV or TSV. The extension follows the chosen type.
- **R9. CSV → TSV:** commas become tabs as the delimiter, and quotation marks around a cell are removed (and doubled quotes `""` inside the cell become a single `"`).
- **R10. TSV → CSV:** tabs become commas as the delimiter, and every cell is wrapped in quotation marks (if it isn't already), so commas inside cells stay safe. Any `"` inside a cell is doubled (`""`), as CSV requires.

- **R11. Tabs or line breaks inside CSV cells (CSV → TSV).** A CSV cell can legally hold a tab or a line break inside its quotes, which would break the TSV file once the quotes are removed. Before converting, warn the user and list the affected cells (row, column). The user can then replace those tabs/line breaks with spaces and continue, or cancel the Save As.

## Non-goals (for v1)
- Text formatting of any kind (see R5).
- Formulas, charts, or anything spreadsheet-like beyond sorting/filtering.
- Other delimited formats (semicolon, pipe) or other extensions (`.txt`).
- Excel (.xlsx) import/export.
- Multi-user / cloud editing.

## Tech stack (recommended)
| Choice | Why |
|---|---|
| **C# / .NET 10** | Native Windows, fast, good tooling. LTS release (moved from .NET 9 in Phase 5). |
| **WPF** | Mature, stable `DataGrid` with UI virtualization, frozen columns, and row headers; easier to ship than WinUI 3. |
| **CommunityToolkit.Mvvm** | MVVM boilerplate (observable properties, commands). |
| **Custom CSV/TSV parser** | Need a byte-offset row index for lazy loading, ragged-row detection, and faithful saves. |
| **xUnit** | Unit tests for parser, writer, conversion and edit model. |
| **Single-file self-contained exe** | Distribution: one download, nothing to install (decided in Phase 5). |

Alternatives considered: WinUI 3 (more modern look, but its DataGrid is in the Community Toolkit and less mature) and Avalonia (cross-platform, not needed).

> Setup note: no .NET SDK is installed on this machine yet. Install with
> `winget install Microsoft.DotNet.SDK.9`.

## Architecture
```
CtsvEditor.sln
├─ src/CtsvEditor.Core      # no UI: parsing, writing, document model, edits, undo
│   ├─ Parsing/              # format from extension, encoding detection, tokenizer, row index, ragged-row report
│   ├─ Document/             # CsvDocument, rows/cells, change tracking, row order
│   ├─ Editing/              # commands (EditCell, DeleteRows, MoveRows, PadRows…) + UndoStack
│   └─ Writing/              # serializer: faithful save, and CSV⇄TSV conversion rules
├─ src/CtsvEditor.App       # WPF UI (views, view models, themes)
└─ tests/CtsvEditor.Core.Tests
```

### Key design points
- **Format from extension** (R1). Only the encoding (BOM, UTF-8 vs. ANSI/Windows-1252) and line endings are detected, from the first ~64 KB. The user can override the encoding.
- **RFC 4180 parsing**, including quoted fields with embedded delimiters, quotes (`""`) and line breaks. The parser records each row's column count so ragged rows (R2) are found in the same pass.
- **Lazy loading**: build an index of row start offsets on a background thread, and parse rows on demand as the grid scrolls. Small files (< ~20 MB) load fully into memory. The ragged-row warning appears once indexing finishes.
- **Row order as a mapping**: deleting and dragging rows (R7) changes a list of row references, not the file data, so moves are cheap and easy to undo even in huge files.
- **Sparse edits**: unedited rows stay as original bytes, and edited rows/cells live in an overlay. A plain Save streams the original bytes for untouched rows.
- **Conversion on Save As** (R8–R10): every row is parsed to plain values and rewritten using the target format's rules, never by find-and-replace on raw text.
- **Undo/redo**: command pattern over the overlay. Every edit is undoable, including bulk ones (paste, delete rows, move rows).
- **Safe save**: write to a temp file, then replace the original in one step; optional `.bak`.

## Features by phase

### Phase 1 — Viewer ✅ (done 2026-12-02)
> Built as planned, except that files load fully into memory (1M rows / 90 MB: ~2.4 s, ~0.9 GB RAM in a Debug build).
> Lazy loading waits until we know how large your files get (open question 3).
> Rows have a fixed height, so line breaks inside a cell are shown as ⏎ (display only).

- Open via File > Open (filtered to `.csv`/`.tsv`), drag-and-drop, and command line (`CtsvEditor.exe file.csv`), rejecting other extensions (R1).
- Spreadsheet-style virtualized grid with row numbers and resizable columns (R3).
- Ragged-row warning listing the problem rows, with short rows padded (R2).
- First row shown as column titles (R3a).
- Freeze top row / first column toggles (R4).
- Status bar: format, encoding, line endings, row/column count.
- Reopen with a different encoding.
- Copy selection to the clipboard as plain text (TSV, for pasting into Excel).

### Phase 2 — Editing ✅ (done 2026-12-02)
> Built as planned. Decisions made along the way:
> - **Delete key**: deletes rows when whole rows are selected (by row number); otherwise clears the selected cells. Ctrl+− always deletes rows.
> - **Alt+Enter** inserts a line break while editing a cell. Column titles are edited by double-clicking the header (or inline when the top row isn't frozen).
> - **Paste** fills from the top-left selected cell; one value pasted onto several cells fills them all. Cells that would fall outside the grid are left out (no rows or columns are added).
> - **Plain Save** keeps each field's original quoting, so untouched rows are byte-identical. An edited cell keeps its column's quotes and gains them if it needs them.
> - **Save As to the other format** writes the new file and then reopens it, so the grid shows exactly what was saved; undo history starts fresh. The original file is not changed.
> - **Encoding**: if a character can't be stored in the file's encoding (e.g. Windows-1252), Save offers to switch to UTF-8 instead of losing it.
> - A **.csv/.tsv extension typed in Save As** wins over the type list.

- Edit cells in place (F2 / type to overwrite / Enter / Tab navigation), plain text only (R5, R6).
- Select whole rows, delete them, and drag them to reorder (R7).
- Undo/redo (Ctrl+Z / Ctrl+Y); unsaved-changes marker in the title bar; prompt on close.
- Paste plain text from the clipboard (TSV from Excel) into a range.
- Save; Save As with the CSV/TSV type choice and conversion rules (R8–R10), including the tab/line-break warning.

### Phase 3 — Find, sort, filter ✅ (done 2026-12-02)
> Built as planned. Decisions made along the way:
> - **Find and Replace** is one modeless window (Ctrl+F / Ctrl+H; F3 / Shift+F3 repeat). It searches the data rows shown in the grid, row by row from the current cell, and wraps around. Column titles aren't searched. Replace All is one undo step and leaves rows hidden by filters alone.
> - **Go To** (Ctrl+G) accepts a row number, a column letter or title, or both ("C120", "120, City").
> - **Sort changes the data** and is undoable (not a view-only sort): up to three levels, Auto/Text/Number/Date. Auto uses numbers or dates only when every non-empty cell in the column is one. Empty cells always go last. The sort is stable. Column headers have a right-click menu: Sort A→Z / Z→A, Sort…, Filter…, Clear Filter, Rename.
> - **Filters only hide rows** (Ctrl+Shift+L). Conditions: contains, doesn't contain, equals, doesn't equal, starts with, ends with, is empty, isn't empty. Filters on several columns must all match. A filtered column shows a filter mark. Row numbers stay the rows' numbers in the file. Rows are checked when a filter is applied; an edited row stays visible until Reapply Filters (Ctrl+Alt+L).
> - **Selection stats** appear in the status bar when two or more cells are selected: count, distinct, and sum/average/min/max of the cells that are numbers.

- Find / Replace (Ctrl+F / Ctrl+H) with match case, whole cell, regex, within column.
- Go to row/column (Ctrl+G).
- Sort by one or more columns (text / numeric / date aware), either as a view or applied to the data.
- Column filters (contains, equals, empty / not empty).
- Column stats for the selection: count, distinct, min/max/sum for numbers.
- Later, if wanted: column operations (insert, delete, rename header, reorder).

### Phase 4 — Polish ✅ (done 2026-12-02)
> Built as planned. Decisions made along the way:
> - **Tabs**: each file opens in its own tab (Open accepts several files; so do drag-and-drop and the command line). Opening a file that's already open switches to its tab. Close with Ctrl+W, the tab's ✕ or a middle-click; Ctrl+Tab / Ctrl+Shift+Tab switch. Each tab keeps its own filters, column widths, current cell and scroll position. Closing the window asks about each file with unsaved changes.
> - **Recent files**: File → Recent Files keeps the last 10, with Clear Recent Files. Files that no longer exist drop off the list when you try to open them.
> - **Theme**: uses the Windows 11 (Fluent) look that comes with WPF (.NET 9 and later), and follows Windows light/dark by default (Settings can force Light or Dark). The grid is restyled to stay compact like a spreadsheet, and the row headers have their own template. Message boxes are drawn by Windows and stay light.
> - **Per-monitor DPI**: an app manifest declares PerMonitorV2, so text stays sharp when the window moves between monitors with different scaling.
> - **Outside changes**: the app watches each open file. When the shown file changes on disk, it asks whether to reload, warning if that would discard unsaved changes. Other tabs are checked when shown. Saving in the app doesn't trigger it. A deleted or moved file gets a status-bar note instead.
> - **Settings** (File → Settings…, saved in `%AppData%\CTSV Editor\settings.json`): theme, grid font and size, encoding for files that have no byte-order mark and aren't valid UTF-8 (Windows-1252 by default; several Western, Central European, Cyrillic, Greek, Turkish, Baltic and East Asian code pages), and whether the freeze choices are remembered.
> - **Zoom**: View → Zoom In (Ctrl+=), Zoom Out (**Ctrl+Shift+−**, since Ctrl+− deletes rows), Reset Zoom (Ctrl+0), and Ctrl+mouse wheel. Column widths scale with the text. The size is remembered.
> - **Frozen parts stand out**: the frozen title row (when it is the column header) and a frozen first column use slightly larger, semi-bold text (about 15% bigger, following zoom) on a faint blue-grey tint (light and dark versions). Frozen cells have their own template because the Fluent cell template ignores Background. The toolbar's Freeze buttons show a checkmark when on.
> - **Export to HTML**: a first column frozen in the editor is frozen in the page too, beside the row numbers. The page's header and frozen column also use slightly larger, semi-bold text and the same tint. When filters are on, you choose to export only the rows shown or all rows. Row numbers stay the file's row numbers. The page has a frozen header and row-number column, search, click-a-title sort (numbers sort as numbers, empty cells last, a third click restores file order), and light/dark following the browser. Only rows in view are drawn, so large exports scroll smoothly. Above 5 million cells the app warns that the page may be slow. Cell text goes in as escaped JSON and is only ever shown as text, and the page's Content-Security-Policy blocks loading anything from elsewhere.

- Tabs for multiple open files; recent files list.
- Light/dark theme following Windows; per-monitor DPI.
- Detect when the file changes outside the app and offer to reload.
- Settings: default encoding, font, whether freeze settings are remembered.
- Font size: View → Zoom In / Zoom Out / Reset (Ctrl+mouse wheel, Ctrl+= to zoom in, Ctrl+0 to reset; zoom out needs a different key because Ctrl+− already deletes rows), applied to the grid and remembered between sessions.
- Export to HTML: File → Export to HTML… writes one stand-alone `.html` file (data, styles and script all inside it; no internet or other files needed) that opens in any browser as a read-only viewer: column titles, row numbers, and a frozen header row while scrolling. Plain text only: cell text is HTML-escaped so nothing in the data can run as code. Exports the rows currently shown (respecting filters and sort order) — to confirm when built.

### Phase 5 — Ship ✅ (done 2026-12-02)
- Installer (MSIX or Inno Setup) or self-contained single-file exe.
- File associations for `.csv` and `.tsv` (optional, opt-in).
- App icon, About box, versioning.
- `README.md` for the GitHub front page:
  - What the app is, with light and dark screenshots.
  - How to download and install it (once distribution is decided).
  - Main features, and the CSV↔TSV conversion rules (R9–R11).
  - Keyboard shortcuts.
  - Building from source (.NET SDK, `dotnet build`, `dotnet test`, the publish command).
  - A link to PLAN.md.
- Choose a license before the repo is shared (none yet).

> **As built:**
> - **.NET 10**: all projects target .NET 10 (LTS). Nothing else needed changing. Under .NET 10's Fluent styles a checked toolbar toggle is filled with the accent colour, so its checkmark now takes the button's text colour.
> - **Distribution**: one self-contained `CtsvEditor.exe` for 64-bit Windows (no installer, no .NET install needed), attached to GitHub Releases. `publish.ps1` runs the tests and writes `artifacts\CtsvEditor-<version>-win-x64.exe` plus a `.sha256` file. The exe isn't code-signed, so SmartScreen may warn on first run.
> - **File associations** (opt-in, File → Settings…): adds CTSV Editor to "Open with" for `.csv` and `.tsv` under HKCU (no admin): a ProgID per type, `OpenWithProgids`, `Applications\CtsvEditor.exe`, and Capabilities + RegisteredApplications so it appears in Settings → Default apps. Windows asks the user before making it the default; the app offers to open that Settings page. Unticking removes everything it wrote. If the exe has moved since it registered, the next start points the registration at the new location. Opening the exe or double-clicking a file while the app is already open starts a new window; that is by design (no single-instance).
> - **Icon, version, About**: a blue grid icon (exe, windows, About box). Version 1.0.0 comes from `<Version>` in the app's project file, with product, company and copyright, shown in the exe's file properties and in Help → About (version, copyright, MIT license, GitHub link, .NET runtime).
> - **README.md** with light and dark screenshots (`docs/screenshots/`), install, features, conversion rules, shortcuts and building from source. **LICENSE**: MIT, © 2026 Thomptronics.
> - Also fixed: column widths now allow for the (larger, semi-bold) column titles, so short-cell columns no longer clip their titles.

### After 1.0 — New documents, columns, growing paste ✅ (done 2026-12-02)
- **File → New** (Ctrl+N, and a toolbar button): a blank document, 16 columns × 32 data rows plus the title row.
- **Delete and move columns**, as with rows (R7).
- **Paste grows the document** to fit what's pasted.

> **As built:**
> - **New**: opens in its own tab as "Untitled 1.csv", "Untitled 2.csv"…, UTF-8 without a byte-order mark, Windows line breaks. The cursor starts in A1, ready to type. Blank column titles show their letter, dimmed, in the header (the file still has a blank title). Save asks where to save it (Save as type can make it TSV); closing it unchanged doesn't ask anything. Reopen with Encoding is off until it has been saved.
> - **Columns**: click a column header to select the whole column (Shift+click for a range, Ctrl+click to add). Drag headers left or right to move columns; a blue line shows where they'll land, the grid scrolls sideways near its edges, and Esc cancels. Several selected columns move together, in order. Edit → Delete Column(s) / Move Column(s) Left / Right, the grid's right-click menu, and the header's right-click menu (which acts on the selected columns when the clicked one is among them) do the same. Delete on a whole-column selection deletes the columns. At least one column always remains. Column widths and filters move with their columns; a filter on a deleted column is removed. Every change is one undo step, and cells keep their original quoting, so undoing gives back the exact file.
> - **Growing paste**: a pasted block that reaches past the last row or column adds empty rows at the bottom and empty columns on the right to fit, in the same undo step as the paste ("Added 2 rows and 19 columns to fit the paste."). The cursor stays where the paste started. With filters on, the new rows are shown. A single value pasted onto a selection still just fills the selection.
> - **Speed**: the grid looks up a row's position next to the last one first, so selecting a whole column in a 300,000-row file takes about a second (it took minutes).
> - Also fixed: after Go To, typing goes straight into the cell (focus used to stay on the grid, not the cell).
> - **Follow-up**: Edit → **Insert Row** (an empty row above the topmost selected row, or above the first data row from the title row) and **Insert Column** (an empty column left of the leftmost selected column); each is one undo step, and with filters on the new row is shown. The toolbar swaps Undo/Redo for Delete Column(s) (Undo and Redo stay in the Edit menu and on Ctrl+Z / Ctrl+Y). Move Column(s) Left / Right and Rename Column Title left the Edit menu; they're still in the column header's right-click menu, by dragging headers, and by double-clicking a header.
> - **Hide the toolbar**: View → Show Toolbar, or a small chevron (⌃/⌄) at the right end of the menu bar, like the ribbon's collapse button. The choice is remembered between runs (settings.json, `ShowToolbar`).
### After 1.1 — Thicker scroll bars
- **Scroll bars twice as thick**: 24 px instead of the Fluent theme's 12. The thumb is 8 px at rest instead of 4, and 16 px under the mouse, where the arrows and track fade in. The theme's sizes are fixed inside its template, so App.xaml has its own scroll bar style that copies the theme's look and animation and takes its colours from the theme (light, dark, high contrast). It applies to every window. (A minimum thumb length was tried for huge files, but WPF's Track clips the thumb rather than honouring it.)

### After 1.1 — Security Answers as Password tooltips in HTML export
- **Rule**: when a column titled "Security Answers" is directly followed by one titled "Password" (titles compared ignoring case and surrounding spaces), Export to HTML leaves Security Answers out. Every row where both cells have text gets the answers as the Password cell's tooltip. If there are several such pairs, each one is handled.
> **As built:** `HtmlExporter.PlanColumns` decides which columns are shown and where tooltips come from. The page's data has only the shown columns, plus a `tips` list of [row, cell, text] entries. So the hidden answers aren't searchable or sortable, but they are still in the file (the tooltip needs them). Cells with such a tooltip have a dotted underline and a help cursor. If a frozen first column was hidden, the first shown column is frozen instead. After exporting, the message says the column was left out.

### After 1.1 — Shaded alternate rows
- **Every other row is faintly shaded**, in the editor and in exported HTML.
> **As built:** the editor uses a faint wash over the grid's own background (`Ctsv.AlternateRow`: 4% black in light, 5% white in dark), set by an AlternationIndex trigger on the row style. The Fluent row template draws a fixed transparent background and ignores the row's Background, so rows use WPF's standard row template (`RowTemplate` in MainWindow.xaml). As a side effect, the inline title row's tint (Freeze Top Row off) now shows too. The stripes follow position in the grid, so with filters or sorting they stay even. Frozen first-column cells, row numbers and selected cells keep their own colours. In exported HTML, rows are striped by their position in the list shown (`tr.alt`), so the stripes follow search and sorting and stay put while scrolling.

### After 1.2 — HTML export from the command line
- `CtsvEditor.exe --export-html <input.csv|.tsv> [<output.html>] [--freeze-first-column]` converts without opening a window, for batch files. The output defaults to the input's name with `.html` in the same folder, and replaces an existing file. Exit code 0 means converted, 1 failed, 2 wrong command line. `/?` or `--help` shows usage.
> **As built:** `App.OnStartup` hands such command lines to `CommandLine` before any window or theme is created. Anything else opens the editor as before. The conversion itself is `HtmlExporter.ConvertFile` in Core (tested): it loads like the editor does (detection plus the Settings fallback code page, ragged rows padded with a note), exports every row, and refuses to overwrite the input. The exe is a Windows app, so it attaches to the console of the batch file or prompt that ran it to print messages, unless output is redirected. Options accept `--`, `-` or `/`. Checked from a real batch file in a console window: messages, exit codes, redirection, spaces in paths, and no lingering process.

### After 1.2 — Links in the HTML export
- In the exported page, a cell that starts with `https://` is a link that opens that address in a new tab.
> **As built:** the page's script makes the links as it draws rows (`fillCell`), so the data, search and sorting are unchanged. The address ends at the first space or line break, and text after it stays plain. Only `https://` is linked (any letter case); an address the browser can't parse stays text.

### After 1.3 — Find highlights the matching cell
- The cell Find lands on is shown in amber with black text, in both themes, until the selection moves or the document is edited. The Find window moves aside if it covers the match.
> **As built:** Find already selected the match, but in the ordinary (or inactive, while the Find window has focus) selection colour. `ShowMatchHighlight` swaps the grid's selection brushes while the found cell is the selection, so nothing has to follow recycled rows. `FindReplaceWindow.MoveClearOf` makes the shortest move that uncovers the cell. Checked in the app: light and dark, frozen first column, matches under the Find window, no match, selecting another cell, Replace All.

## Testing
- **Parser tests**: RFC 4180 edge cases, embedded line breaks, BOMs, mixed line endings, empty fields, very long fields.
- **Ragged-row tests** (R2): short and long rows are reported correctly, and padding brings all rows to the widest width without losing data.
- **Extension tests** (R1): `.csv`/`.tsv` open (any letter case); other extensions are refused.
- **Save tests**: open → save with no edits gives a byte-identical file (for files with no ragged rows).
- **Conversion tests** (R9, R10): CSV→TSV removes surrounding quotes and un-doubles `""`; TSV→CSV quotes every cell and doubles inner `"`; CSV→TSV→CSV keeps every cell's value; cells with tabs/line breaks trigger the warning.
- **Row operation tests** (R7): delete and move, single and multiple rows, and the undo of each, restore the exact prior state. The title row (R3a) can't be deleted or moved, and no row can be moved above it.
- **Performance check**: a generated 1 GB / 10M-row file — time to first rows, scrolling, dragging rows, search, save.
- Manual UI check each phase, including freeze panes and drag-to-reorder.

## Open questions (answered)
1. WPF (recommended) vs. WinUI 3 for the UI? → **WPF.**
2. Target .NET 9, or .NET 8 LTS? → **.NET 9**, moved to **.NET 10** (LTS) in Phase 5.
3. How large are the biggest files you expect to open? (Decides how much effort goes into lazy loading in Phase 1.)
4. Distribution: just a local exe for yourself, or an installer for others? → **A single self-contained exe**, published on GitHub Releases.
5. Source control: create a git repo here (and a GitHub remote)? → **Yes**: `Thomptronics/ctsv-editor` (private).
