using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;

namespace CtsvEditor.Core.Exporting;

/// <summary>One row to export, with its row number in the file (kept when exporting filtered rows).</summary>
public readonly record struct ExportRow(int Number, CsvRow Row);

/// <summary>
/// Writes a stand-alone HTML file that works as a read-only viewer in any browser: the data is embedded
/// as JSON, and a small script shows it with a frozen header row, row numbers, search and click-to-sort.
/// The first column can be frozen too, as in the editor. Frozen parts use slightly larger text on a tinted background.
/// Nothing is loaded from elsewhere, and cell text is only ever shown as text, never run as HTML or script.
/// A web address at the start of a cell (https:// only) is a link that opens in a new tab.
/// <para>
/// One special rule: a column titled "Security Answers" directly followed by one titled "Password" is left out of
/// the page, and each Password cell shows that row's Security Answers as its tooltip (when both cells have text).
/// </para>
/// </summary>
public static class HtmlExporter
{
    // Escapes < > & ' + so the JSON can sit inside a <script> element without ending it early,
    // while keeping accented and other non-ASCII letters readable.
    private static readonly JavaScriptEncoder s_encoder = JavaScriptEncoder.Create(UnicodeRanges.All);

    public static string Build(CsvDocument doc, IEnumerable<ExportRow> rows, DateTime exportedAt, bool freezeFirstColumn = false)
    {
        var sb = new StringBuilder(Template.Length + 64 * Math.Max(1, doc.Rows.Count));
        int dataAt = Template.IndexOf(DataMarker, StringComparison.Ordinal);
        string head = Template[..dataAt]
            .Replace(TitleMarker, WebUtility.HtmlEncode(doc.FileName), StringComparison.Ordinal);
        sb.Append(head);
        sb.Append(BuildJson(doc, rows, exportedAt, freezeFirstColumn));
        sb.Append(Template, dataAt + DataMarker.Length, Template.Length - dataAt - DataMarker.Length);
        return sb.ToString();
    }

    /// <summary>Writes the HTML file (UTF-8), replacing it only once the new one is complete.</summary>
    public static void Save(string path, CsvDocument doc, IEnumerable<ExportRow> rows, DateTime exportedAt,
        bool freezeFirstColumn = false)
    {
        string html = Build(doc, rows, exportedAt, freezeFirstColumn);
        string temp = path + ".tmp";
        File.WriteAllText(temp, html, new UTF8Encoding(false));
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Where a converted file goes by default: next to the input, same name, .html extension.</summary>
    public static string DefaultOutputPath(string inputPath) => Path.ChangeExtension(Path.GetFullPath(inputPath), ".html");

    /// <summary>
    /// Loads a .csv or .tsv file and exports all its rows to an HTML page, as Export to HTML does, without opening
    /// the editor (the command-line conversion). An existing output file is replaced. Returns the loaded document and
    /// the full output path.
    /// </summary>
    /// <param name="outputPath">The page to write; null means <see cref="DefaultOutputPath"/>.</param>
    /// <param name="fallback">Encoding for files with no byte-order mark that aren't valid UTF-8 (Windows-1252 if null).</param>
    /// <exception cref="UnsupportedFileTypeException">The input isn't a .csv or .tsv file.</exception>
    /// <exception cref="ArgumentException">The output path is the input file itself.</exception>
    public static (CsvDocument Document, string OutputPath) ConvertFile(string inputPath, string? outputPath, DateTime exportedAt,
        Encoding? fallback = null, bool freezeFirstColumn = false)
    {
        string input = Path.GetFullPath(inputPath);
        string output = outputPath is null ? DefaultOutputPath(input) : Path.GetFullPath(outputPath);
        if (string.Equals(input, output, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("The HTML file can't replace the file being converted.", nameof(outputPath));

        var doc = DocumentLoader.Load(input, encoding: null, fallback);
        Save(output, doc, doc.Rows.Select((row, i) => new ExportRow(i + 1, row)), exportedAt, freezeFirstColumn);
        return (doc, output);
    }

    public const string SecurityAnswersTitle = "Security Answers";
    public const string PasswordTitle = "Password";

    /// <summary>
    /// The columns the page shows, in order, and for each shown column that gets tooltips, the hidden column they come
    /// from: every "Security Answers" column directly followed by a "Password" column (titles compared ignoring case and
    /// surrounding spaces) is hidden, and its text becomes the Password cells' tooltips.
    /// </summary>
    public static (int[] Shown, IReadOnlyDictionary<int, int> TooltipFrom) PlanColumns(CsvDocument doc)
    {
        var tooltipFrom = new Dictionary<int, int>();
        for (int c = 0; c + 1 < doc.ColumnCount; c++)
            if (IsTitle(doc.TitleRow[c], SecurityAnswersTitle) && IsTitle(doc.TitleRow[c + 1], PasswordTitle))
                tooltipFrom[c + 1] = c;
        var hidden = tooltipFrom.Values.ToHashSet();
        return (Enumerable.Range(0, doc.ColumnCount).Where(c => !hidden.Contains(c)).ToArray(), tooltipFrom);
    }

    private static bool IsTitle(string title, string wanted) => string.Equals(title.Trim(), wanted, StringComparison.OrdinalIgnoreCase);

    private static string BuildJson(CsvDocument doc, IEnumerable<ExportRow> rows, DateTime exportedAt, bool freezeFirstColumn)
    {
        var (shown, tooltipFrom) = PlanColumns(doc);
        var tips = new List<(int Row, int Cell, string Text)>();
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Encoder = s_encoder }))
        {
            w.WriteStartObject();
            w.WriteString("file", doc.FileName);
            w.WriteString("exported", exportedAt.ToString("yyyy-MM-dd HH:mm"));
            w.WriteNumber("totalRows", doc.Rows.Count);
            w.WriteBoolean("freezeFirstColumn", freezeFirstColumn && shown.Length > 0);
            w.WriteStartArray("columns");
            foreach (int c in shown)
                w.WriteStringValue(string.IsNullOrWhiteSpace(doc.TitleRow[c]) ? ColumnNames.Letter(c) : doc.TitleRow[c]);
            w.WriteEndArray();
            // Each row: [row number, cell, cell, …], shown columns only.
            w.WriteStartArray("rows");
            int rowPos = 0;
            foreach (var (number, row) in rows)
            {
                w.WriteStartArray();
                w.WriteNumberValue(number);
                for (int k = 0; k < shown.Length; k++)
                {
                    string value = row[shown[k]];
                    w.WriteStringValue(value);
                    if (tooltipFrom.TryGetValue(shown[k], out int from) && !string.IsNullOrWhiteSpace(value)
                        && !string.IsNullOrWhiteSpace(row[from]))
                        tips.Add((rowPos, k + 1, row[from]));
                }
                w.WriteEndArray();
                rowPos++;
            }
            w.WriteEndArray();
            // Tooltips from hidden columns: [position in rows, position in that row's array, text], only where there is one.
            w.WriteStartArray("tips");
            foreach (var (r, cell, text) in tips)
            {
                w.WriteStartArray();
                w.WriteNumberValue(r);
                w.WriteNumberValue(cell);
                w.WriteStringValue(text);
                w.WriteEndArray();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    private const string TitleMarker = "{{TITLE}}";
    private const string DataMarker = "{{DATA}}";

    private const string Template = """
<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'">
<meta name="generator" content="CTSV Editor">
<title>{{TITLE}}</title>
<style>
  :root { color-scheme: light dark; --bg:#fff; --fg:#1b1b1b; --muted:#6e6e6e; --line:#d8d8d8; --head:#f3f3f3; --hover:#eef5fc; --accent:#0067c0; --mark:#fff3b0; --frozen:#e5edf6; --alt:rgba(0,0,0,.04); }
  @media (prefers-color-scheme: dark) {
    :root { --bg:#1f1f1f; --fg:#e8e8e8; --muted:#9e9e9e; --line:#3c3c3c; --head:#2a2a2a; --hover:#26323d; --accent:#4ca6ff; --mark:#5c4b00; --frozen:#263445; --alt:rgba(255,255,255,.05); }
  }
  * { box-sizing: border-box; }
  html, body { margin: 0; height: 100%; background: var(--bg); color: var(--fg); font: 14px "Segoe UI", system-ui, -apple-system, sans-serif; }
  body { display: flex; flex-direction: column; }
  header { display: flex; flex-wrap: wrap; align-items: center; gap: 8px 16px; padding: 10px 14px; border-bottom: 1px solid var(--line); }
  h1 { font-size: 16px; font-weight: 600; margin: 0; overflow-wrap: anywhere; }
  .info { color: var(--muted); font-size: 13px; }
  input[type=search] { margin-left: auto; min-width: 220px; padding: 5px 8px; font: inherit; color: inherit; background: var(--bg); border: 1px solid var(--line); border-radius: 4px; }
  #wrap { flex: 1; overflow: auto; }
  table { border-collapse: separate; border-spacing: 0; table-layout: fixed; }
  th, td { height: 24px; padding: 0 6px; border-right: 1px solid var(--line); border-bottom: 1px solid var(--line);
           white-space: nowrap; overflow: hidden; text-overflow: ellipsis; text-align: left; vertical-align: middle; }
  thead th { position: sticky; top: 0; z-index: 2; background: var(--frozen); font-weight: 600; font-size: 15px; cursor: pointer; user-select: none; }
  thead th:hover { color: var(--accent); }
  th.num, td.num { position: sticky; left: 0; z-index: 1; background: var(--head); color: var(--muted); text-align: right; font-weight: normal; }
  thead th.num { z-index: 3; cursor: default; }
  /* A frozen first column (as frozen in the editor) stays beside the row numbers, with slightly larger text and a tint. */
  .frozen { position: sticky; left: var(--numw, 0px); z-index: 1; background: var(--frozen); font-size: 15px; font-weight: 600; border-right: 2px solid var(--line); }
  thead th.frozen { z-index: 3; }
  /* Every other row is faintly shaded (by position in the list shown, so it follows sorting and search). */
  tbody tr.alt { background: var(--alt); }
  tbody tr:hover td { background: var(--hover); }
  tbody tr:hover td.num { background: var(--head); }
  tbody tr:hover td.frozen { background: var(--hover); }
  tr.spacer td { border: 0; padding: 0; height: auto; background: none !important; }
  td.tip { text-decoration: underline dotted var(--muted); text-underline-offset: 3px; cursor: help; }
  td a { color: var(--accent); text-decoration: underline; text-underline-offset: 2px; }
  td a:focus-visible { outline: 2px solid var(--accent); outline-offset: -2px; }
  .arrow { color: var(--accent); }
  .empty { padding: 24px; color: var(--muted); }
  footer { padding: 4px 14px; border-top: 1px solid var(--line); color: var(--muted); font-size: 12px; }
</style>
</head>
<body>
<header>
  <h1 id="title"></h1>
  <span class="info" id="count"></span>
  <input type="search" id="search" placeholder="Search…" aria-label="Search the rows">
</header>
<div id="wrap"><table id="grid"><colgroup id="cols"></colgroup><thead><tr id="head"></tr></thead><tbody id="body"></tbody></table>
<div class="empty" id="empty" hidden>No rows match your search.</div></div>
<footer id="foot"></footer>
<script type="application/json" id="data">{{DATA}}</script>
<script>
(function () {
  "use strict";
  var data = JSON.parse(document.getElementById("data").textContent);
  var cols = data.columns, rows = data.rows, ROW_H = 24, OVERSCAN = 20, frozen = !!data.freezeFirstColumn;
  var view = rows.map(function (_, i) { return i; });
  // Tooltips taken from a hidden column (e.g. Security Answers on Password cells): tipAt[row][cell] = text.
  var tipAt = {};
  (data.tips || []).forEach(function (t) { (tipAt[t[0]] || (tipAt[t[0]] = {}))[t[1]] = t[2]; });
  var sortCol = -1, sortDir = 1, query = "";
  var wrap = document.getElementById("wrap"), body = document.getElementById("body"), head = document.getElementById("head");

  document.title = data.file;
  document.getElementById("title").textContent = data.file;
  document.getElementById("foot").textContent = "Exported from CTSV Editor on " + data.exported +
    (rows.length < data.totalRows ? " — " + rows.length.toLocaleString() + " of " + data.totalRows.toLocaleString() + " rows (filtered)" : "") +
    ". Read-only: click a column title to sort, type in Search to find rows.";

  // Column widths from the longest text in the first rows, in character widths.
  var colgroup = document.getElementById("cols");
  var digits = String(rows.length ? rows[rows.length - 1][0] : 1).length;
  addCol(Math.max(3, digits + 2));
  cols.forEach(function (name, c) {
    var longest = name.length + 2;
    for (var r = 0; r < Math.min(rows.length, 300); r++) longest = Math.max(longest, firstLine(rows[r][c + 1]).length);
    addCol(Math.min(Math.max(longest + 2, 5), 45));
  });
  function addCol(ch) { var el = document.createElement("col"); el.style.width = ch + "ch"; colgroup.appendChild(el); }

  var numTh = document.createElement("th"); numTh.className = "num"; numTh.textContent = "#"; head.appendChild(numTh);
  cols.forEach(function (name, c) {
    var th = document.createElement("th");
    if (frozen && c === 0) th.className = "frozen";
    th.title = "Sort by " + name;
    th.addEventListener("click", function () { sortBy(c); });
    head.appendChild(th);
  });

  function firstLine(s) { var i = s.search(/[\r\n]/); return i < 0 ? s : s.slice(0, i); }
  function shown(s) { return s.replace(/\r\n|\r|\n/g, " ⏎ ").replace(/\t/g, " "); }

  // A cell that starts with https:// becomes a link to that address, opened in a new tab. The address ends at the
  // first space or line break; any text after it stays plain text. Only https is ever linked.
  var LINK = /^(\s*)(https:\/\/\S*[^\s,;])([\s\S]*)$/i;
  function fillCell(td, s) {
    var m = LINK.exec(s), url = null;
    if (m) { try { url = new URL(m[2]); } catch (e) { } }      // not a usable address: show it as text
    if (!url) { td.textContent = shown(s); return; }
    var a = document.createElement("a");
    a.href = url.href; a.target = "_blank"; a.rel = "noopener noreferrer"; a.textContent = m[2];
    td.append(shown(m[1]), a, shown(m[3]));
  }

  function renderHead() {
    cols.forEach(function (name, c) {
      var th = head.children[c + 1];
      th.textContent = name;
      if (c === sortCol) {
        var a = document.createElement("span"); a.className = "arrow";
        a.textContent = sortDir > 0 ? " ▲" : " ▼"; th.appendChild(a);
      }
    });
  }

  function sortBy(c) {
    if (sortCol === c && sortDir < 0) { sortCol = -1; sortDir = 1; }      // third click: back to file order
    else if (sortCol === c) { sortDir = -1; }
    else { sortCol = c; sortDir = 1; }
    apply();
  }

  var NUM = /^\s*[-+]?[$€£]?\s*\d[\d,]*(\.\d+)?\s*%?\s*$/;
  function asNumber(s) { return NUM.test(s) ? parseFloat(s.replace(/[^\d.+-]/g, "")) : NaN; }
  var collator = new Intl.Collator(undefined, { numeric: true, sensitivity: "base" });

  function apply() {
    var q = query.toLowerCase();
    view = [];
    for (var i = 0; i < rows.length; i++) {
      if (!q) { view.push(i); continue; }
      var r = rows[i];
      for (var c = 1; c < r.length; c++) if (r[c].toLowerCase().indexOf(q) >= 0) { view.push(i); break; }
    }
    if (sortCol >= 0) {
      var k = sortCol + 1, allNum = true;
      for (var j = 0; j < view.length && allNum; j++) { var v = rows[view[j]][k]; if (v !== "" && isNaN(asNumber(v))) allNum = false; }
      view.sort(function (a, b) {
        var x = rows[a][k], y = rows[b][k];
        if (x === "" || y === "") return x === y ? a - b : (x === "" ? 1 : -1);   // empty cells last
        var d = allNum ? asNumber(x) - asNumber(y) : collator.compare(x, y);
        return d ? d * sortDir : a - b;
      });
    }
    renderHead();
    document.getElementById("count").textContent = (view.length === rows.length ? "" : view.length.toLocaleString() + " of ") +
      rows.length.toLocaleString() + " rows × " + cols.length + " columns";
    document.getElementById("empty").hidden = view.length > 0;
    wrap.scrollTop = 0;
    render();
  }

  // Only the rows in sight are in the page, so even very large files scroll smoothly.
  function spacer(h) {
    var tr = document.createElement("tr"); tr.className = "spacer";
    var td = document.createElement("td"); td.colSpan = cols.length + 1; td.style.height = h + "px";
    tr.appendChild(td); return tr;
  }
  function render() {
    var first = Math.max(0, Math.floor(wrap.scrollTop / ROW_H) - OVERSCAN);
    var count = Math.ceil(wrap.clientHeight / ROW_H) + 2 * OVERSCAN;
    var last = Math.min(view.length, first + count);
    var frag = document.createDocumentFragment();
    frag.appendChild(spacer(first * ROW_H));
    for (var i = first; i < last; i++) {
      var r = rows[view[i]], tips = tipAt[view[i]], tr = document.createElement("tr");
      if (i % 2) tr.className = "alt";
      var n = document.createElement("td"); n.className = "num"; n.textContent = r[0].toLocaleString(); tr.appendChild(n);
      for (var c = 1; c < r.length; c++) {
        var td = document.createElement("td"); fillCell(td, r[c]);
        if (frozen && c === 1) td.className = "frozen";
        if (tips && tips[c] !== undefined) { td.title = tips[c]; td.classList.add("tip"); }
        else if (r[c].length > 40 || /[\r\n\t]/.test(r[c])) td.title = r[c];
        tr.appendChild(td);
      }
      frag.appendChild(tr);
    }
    frag.appendChild(spacer((view.length - last) * ROW_H));
    body.replaceChildren(frag);
    placeFrozen();
  }

  // The frozen column sits just right of the row numbers. Their width can change as rows and fonts load,
  // so it is measured again whenever rows are drawn.
  var numW = -1;
  function placeFrozen() {
    if (!frozen) return;
    var w = numTh.getBoundingClientRect().width;
    if (w !== numW) { numW = w; document.documentElement.style.setProperty("--numw", w + "px"); }
  }

  var pending = false;
  wrap.addEventListener("scroll", function () {
    if (!pending) { pending = true; requestAnimationFrame(function () { pending = false; render(); }); }
  });
  window.addEventListener("resize", render);
  var timer;
  document.getElementById("search").addEventListener("input", function (e) {
    clearTimeout(timer); timer = setTimeout(function () { query = e.target.value; apply(); }, 150);
  });
  apply();
})();
</script>
</body>
</html>
""";
}
