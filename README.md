# CTSV Editor

A small, fast Windows app for viewing and editing **CSV** and **TSV** files in a spreadsheet-style grid, without
the spreadsheet getting in the way. It changes nothing you didn't edit: the encoding, line endings and quoting of
a file are kept as they were.

![CTSV Editor in the light theme](docs/screenshots/light.png)

![CTSV Editor in the dark theme](docs/screenshots/dark.png)

## Download and install

1. Download `CtsvEditor-<version>-win-x64.exe` from the [Releases](https://github.com/Thomptronics/ctsv-editor/releases) page.
2. Put it anywhere you like (for example `C:\Tools\CTSV Editor\`) and run it.

That's it: it's a single file with .NET built in, so there's nothing to install. It needs 64-bit Windows 10 or 11.
Windows SmartScreen may warn about an unrecognised app the first time; choose **More info → Run anyway**.

**Opening files by double-clicking.** In **File → Settings…**, tick *Add CTSV Editor to the "Open with" list for
.csv and .tsv files*. This is for your Windows account only and doesn't need admin rights. Windows then lets you choose
CTSV Editor as the default app for those files (the Settings window links straight to the right page). Untick it to
remove everything it added. If you move the exe, it updates the registration the next time it starts.

Settings are kept in `%AppData%\CTSV Editor\settings.json`. To uninstall, untick the option above, then delete the exe
and that folder.

## Features

- **Opens `.csv` and `.tsv` files**, each in its own tab. Open several at once, drag them onto the window, or pass
  them on the command line. The extension decides the delimiter: commas for `.csv`, tabs for `.tsv`.
- **Start a new one** with **File → New**: a blank sheet of 16 columns × 32 rows that grows as you paste into it.
- **Grid with row numbers and column titles.** The first row of the file is always the column titles. Every other
  row is faintly shaded (in exported pages too), so it's easier to follow a row across.
- **Freeze the top row and/or the first column** (View menu or toolbar). Frozen parts are shaded, larger and bold.
- **Hide the toolbar** with View → Show Toolbar or the small chevron at the right end of the menu bar.
- **Edit cells** (double-click, F2 or just type), cut, copy and paste (plain text only), and clear cells.
- **Rows and columns:** select them by clicking row numbers or column headers, delete them, or drag them to a new
  place. Edit → Insert Row adds an empty row above the current one, and Insert Column an empty column to its left.
- **Paste anything:** if what you paste reaches past the last row or column, rows and columns are added to fit.
- **Undo and redo** for every change, including paste, sort, Replace All and moving or deleting rows and columns.
- **Find and Replace** with match case, whole cell, regular expressions and "this column only". The
  matching cell is highlighted in amber. **Go To** a row.
- **Sort** by up to three columns (text, number or date), and **filter** rows by a condition on any column.
- **Ragged files are repaired:** if rows have different numbers of cells, you're told which, and short rows are
  padded so nothing is lost.
- **Encodings:** UTF-8 (with or without a byte-order mark), UTF-16, and a fallback code page (Windows-1252 by
  default) for older files. **File → Reopen with Encoding** changes it for one file. If you type a character the
  file's encoding can't hold, Save offers to switch to UTF-8.
- **Save As CSV or TSV** to convert between the two (see below).
- **Export to HTML:** a single, self-contained web page that anyone can open in a browser, with search, sorting and
  the frozen first column if you had one. Cells that start with `https://` become links. It also works from a batch
  file, without opening a window (see below).
- **Light and dark themes** that follow Windows, or pick one. Zoom the grid text in and out.
- **Notices outside changes:** if another program changes an open file, you're offered a reload.

### Converting between CSV and TSV

Use **File → Save As** and choose the other type.

- **CSV → TSV:** commas become tabs, quotation marks around cells are removed, and doubled quotes (`""`) inside a
  cell become a single `"`. A CSV cell can contain a tab or a line break, which would break a TSV file, so you're
  shown a list of those cells first and can replace them with spaces or cancel.
- **TSV → CSV:** tabs become commas, every cell is wrapped in quotation marks so commas inside cells stay safe, and
  any `"` inside a cell is doubled (`""`).

The original file isn't changed; the new file opens in its place.

### Converting to HTML from a batch file or the command line

```bat
CtsvEditor.exe --export-html "C:\Data\inventory.csv"
```

This writes `C:\Data\inventory.html`: same folder and name, with an `.html` extension. It replaces the file if it's
already there. No window opens. Optional extras:

- A second file name sets where the page goes: `CtsvEditor.exe --export-html inventory.tsv "D:\Reports\stock.html"`
- `--freeze-first-column` keeps the first column in place when scrolling sideways in the page.

A message saying what was exported, or why it failed, is printed to the console. The exit code (`%ERRORLEVEL%`) is
**0** when converted, **1** if it failed (file not found, not a `.csv`/`.tsv`, can't write the page), and **2** for a
wrong command line. Batch files wait for each conversion to finish. To convert every CSV file in a folder:

```bat
for %%f in (*.csv) do CtsvEditor.exe --export-html "%%f"
```

`CtsvEditor.exe /?` shows this help. Files without a byte-order mark that aren't valid UTF-8 are read with the
fallback encoding chosen in Settings, as in the editor.

## Keyboard shortcuts

| Action | Keys |
|---|---|
| New | Ctrl+N |
| Open | Ctrl+O |
| Save / Save As | Ctrl+S / Ctrl+Shift+S |
| Close tab | Ctrl+W or Ctrl+F4 |
| Next / previous tab | Ctrl+Tab / Ctrl+Shift+Tab |
| Undo / Redo | Ctrl+Z / Ctrl+Y |
| Cut / Copy / Paste | Ctrl+X / Ctrl+C / Ctrl+V |
| Edit the current cell | F2 (or start typing) |
| Clear cells (or delete whole selected rows or columns) | Delete |
| Delete selected rows | Ctrl+− |
| Select all | Ctrl+A |
| Find / Replace | Ctrl+F / Ctrl+H |
| Find next / previous | F3 / Shift+F3 |
| Go to row | Ctrl+G |
| Filter the current column | Ctrl+Shift+L |
| Reapply filters | Ctrl+Alt+L |
| Zoom in / out / reset | Ctrl+= / Ctrl+Shift+− / Ctrl+0 (or Ctrl+mouse wheel) |

## Building from source

You need Windows and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
git clone https://github.com/Thomptronics/ctsv-editor.git
cd ctsv-editor
dotnet build
dotnet test
dotnet run --project src/CtsvEditor.App
```

To build the release exe (runs the tests, then writes `artifacts\CtsvEditor-<version>-win-x64.exe` and its SHA-256):

```powershell
.\publish.ps1
```

That script runs this publish command, which you can also run yourself:

```powershell
dotnet publish src/CtsvEditor.App -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o artifacts\publish
```

The version number is `<Version>` in [src/CtsvEditor.App/CtsvEditor.App.csproj](src/CtsvEditor.App/CtsvEditor.App.csproj).

### Project layout

- `src/CtsvEditor.Core` — no UI: parsing, encodings, the document model, editing and undo, sorting, filtering, saving,
  conversion and HTML export.
- `src/CtsvEditor.App` — the WPF app (C#, .NET 10, CommunityToolkit.Mvvm).
- `tests/CtsvEditor.Core.Tests` — xUnit tests for the core.

The requirements, design decisions and history are in [PLAN.md](PLAN.md).

## License

[MIT](LICENSE) © 2026 Thomptronics
