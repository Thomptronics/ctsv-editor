using System.Runtime.InteropServices;
using CtsvEditor.Core;
using CtsvEditor.Core.Exporting;

namespace CtsvEditor.App;

/// <summary>
/// Converting without opening a window, for batch files and scripts:
/// <code>CtsvEditor.exe --export-html input.csv [output.html] [--freeze-first-column]</code>
/// The output defaults to the input's name with an .html extension, in the same folder, and is replaced if it exists.
/// Messages go to the console the command was run from, and the exit code says how it went (see <see cref="ExitCode"/>).
/// Any other command line opens the editor as before.
/// </summary>
public static class CommandLine
{
    public enum ExitCode { Success = 0, Failed = 1, Usage = 2 }

    private const string ExportHtml = "export-html";
    private const string FreezeFirstColumn = "freeze-first-column";

    private const string UsageText = """
        CTSV Editor: convert a CSV or TSV file to a self-contained HTML page.

          CtsvEditor.exe --export-html <input.csv|input.tsv> [<output.html>] [--freeze-first-column]

          <output.html>            Where to write the page. Default: the input's name with .html, in the same
                                   folder. An existing file is replaced.
          --freeze-first-column    Keep the first column in place when scrolling sideways in the page.

        Exit code: 0 converted, 1 failed (e.g. file not found or not .csv/.tsv), 2 wrong command line.
        Run CtsvEditor.exe with just file names (or nothing) to open the editor.
        """;

    /// <summary>True if the command line asks for a conversion (or for this help), not for the editor.</summary>
    public static bool IsCommand(string[] args) =>
        args.Length > 0 && (IsOption(args[0], ExportHtml) || args[0] is "/?" or "-?" || IsOption(args[0], "help"));

    /// <summary>Runs the command and returns the exit code.</summary>
    public static int Run(string[] args)
    {
        AttachToParentConsole();
        if (!IsOption(args[0], ExportHtml))
        {
            Console.Out.WriteLine(UsageText);
            return (int)ExitCode.Success;
        }

        bool freeze = false;
        var paths = new List<string>();
        foreach (string arg in args.Skip(1))
        {
            if (IsOption(arg, FreezeFirstColumn)) freeze = true;
            else if (arg.StartsWith("--", StringComparison.Ordinal)) return Usage($"Unknown option: {arg}");
            else paths.Add(arg);
        }
        if (paths.Count is < 1 or > 2) return Usage(paths.Count == 0 ? "No input file given." : "Too many file names.");

        try
        {
            var fallback = EncodingChoices.Fallback(AppSettings.Load().FallbackCodePage);   // as the editor would read it
            var (doc, output) = HtmlExporter.ConvertFile(paths[0], paths.Count > 1 ? paths[1] : null, DateTime.Now, fallback, freeze);
            if (doc.RaggedRows is { } ragged)
                Console.Error.WriteLine($"Note: {ragged.Entries.Count:N0} row(s) had a different number of cells than the titles; " +
                                        "they were padded so nothing is lost.");
            Console.Out.WriteLine($"Exported {doc.Rows.Count:N0} rows to {output}");
            return (int)ExitCode.Success;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                       or NotSupportedException or UnsupportedFileTypeException or OutOfMemoryException
                                       or System.Security.SecurityException)
        {
            Console.Error.WriteLine($"Couldn't convert \"{paths[0]}\": {ex.Message}");
            return (int)ExitCode.Failed;
        }
    }

    private static int Usage(string problem)
    {
        Console.Error.WriteLine(problem);
        Console.Error.WriteLine();
        Console.Error.WriteLine(UsageText);
        return (int)ExitCode.Usage;
    }

    /// <summary>Accepts --name, -name and /name, in any letter case.</summary>
    private static bool IsOption(string arg, string name) =>
        arg.Length > 1 && (arg[0] is '-' or '/') && string.Equals(arg.TrimStart('-', '/'), name, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The exe is a Windows app, so it has no console of its own. Use the one of the batch file or command prompt that
    /// started it, unless the output is already redirected (e.g. "> log.txt"), which works without this.
    /// </summary>
    private static void AttachToParentConsole()
    {
        if (GetStdHandle(StdOutputHandle) == IntPtr.Zero) AttachConsole(AttachParentProcess);
    }

    private const int StdOutputHandle = -11;
    private const int AttachParentProcess = -1;

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetStdHandle(int handle);

    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int processId);
}
