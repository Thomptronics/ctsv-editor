using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace CtsvEditor.App;

/// <summary>
/// Opt-in "Open with" registration for .csv and .tsv, for the current user only (HKCU, no admin rights).
/// It adds CTSV Editor to each type's Open with list and to Settings → Default apps; Windows itself asks
/// the user before making it the default. Unregister removes everything Register wrote.
/// </summary>
public static class FileAssociations
{
    public static readonly string[] Extensions = [".csv", ".tsv"];

    private const string Classes = @"Software\Classes";
    private const string ExeName = "CtsvEditor.exe";
    private const string CapabilitiesKey = @"Software\CtsvEditor\Capabilities";
    private const string RegisteredApplications = @"Software\RegisteredApplications";

    private static string ProgId(string ext) => "CtsvEditor" + ext;   // CtsvEditor.csv, CtsvEditor.tsv
    private static string Command(string exe) => $"\"{exe}\" \"%1\"";

    /// <summary>The running exe; this is the path the registration points at.</summary>
    public static string ExePath => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, ExeName);

    /// <summary>The exe path the current registration opens, or null when not registered.</summary>
    public static string? RegisteredExe()
    {
        using var key = Registry.CurrentUser.OpenSubKey($@"{Classes}\{ProgId(".csv")}\shell\open\command");
        if (key?.GetValue(null) is not string command) return null;
        // "C:\path\CtsvEditor.exe" "%1"
        int end = command.IndexOf('"', 1);
        return command.StartsWith('"') && end > 1 ? command[1..end] : null;
    }

    public static bool IsRegistered => RegisteredExe() is not null;

    public static void Register()
    {
        string exe = ExePath;
        var cu = Registry.CurrentUser;   // a predefined key: not ours to close

        foreach (var ext in Extensions)
        {
            string kind = ext == ".csv" ? "CSV" : "TSV";
            using (var prog = cu.CreateSubKey($@"{Classes}\{ProgId(ext)}"))
            {
                prog.SetValue(null, $"{kind} File");
                prog.SetValue("FriendlyTypeName", $"{kind} File");
            }
            using (var icon = cu.CreateSubKey($@"{Classes}\{ProgId(ext)}\DefaultIcon"))
                icon.SetValue(null, $"\"{exe}\",0");
            using (var cmd = cu.CreateSubKey($@"{Classes}\{ProgId(ext)}\shell\open\command"))
                cmd.SetValue(null, Command(exe));
            using (var openWith = cu.CreateSubKey($@"{Classes}\{ext}\OpenWithProgids"))
                openWith.SetValue(ProgId(ext), Array.Empty<byte>(), RegistryValueKind.None);
        }

        // Applications\CtsvEditor.exe: the name and types shown in the Open with list.
        using (var app = cu.CreateSubKey($@"{Classes}\Applications\{ExeName}"))
            app.SetValue("FriendlyAppName", AppInfo.Name);
        using (var types = cu.CreateSubKey($@"{Classes}\Applications\{ExeName}\SupportedTypes"))
            foreach (var ext in Extensions) types.SetValue(ext, "");
        using (var cmd = cu.CreateSubKey($@"{Classes}\Applications\{ExeName}\shell\open\command"))
            cmd.SetValue(null, Command(exe));

        // Capabilities + RegisteredApplications: lists the app in Settings → Apps → Default apps.
        using (var caps = cu.CreateSubKey(CapabilitiesKey))
        {
            caps.SetValue("ApplicationName", AppInfo.Name);
            caps.SetValue("ApplicationDescription", "View and edit CSV and TSV files.");
            caps.SetValue("ApplicationIcon", $"\"{exe}\",0");
        }
        using (var assoc = cu.CreateSubKey($@"{CapabilitiesKey}\FileAssociations"))
            foreach (var ext in Extensions) assoc.SetValue(ext, ProgId(ext));
        using (var reg = cu.CreateSubKey(RegisteredApplications))
            reg.SetValue(AppInfo.Name, CapabilitiesKey);

        NotifyShell();
    }

    public static void Unregister()
    {
        var cu = Registry.CurrentUser;   // a predefined key: not ours to close
        foreach (var ext in Extensions)
        {
            cu.DeleteSubKeyTree($@"{Classes}\{ProgId(ext)}", throwOnMissingSubKey: false);
            using var openWith = cu.OpenSubKey($@"{Classes}\{ext}\OpenWithProgids", writable: true);
            openWith?.DeleteValue(ProgId(ext), throwOnMissingValue: false);
        }
        cu.DeleteSubKeyTree($@"{Classes}\Applications\{ExeName}", throwOnMissingSubKey: false);
        cu.DeleteSubKeyTree(@"Software\CtsvEditor", throwOnMissingSubKey: false);
        using (var reg = cu.OpenSubKey(RegisteredApplications, writable: true))
            reg?.DeleteValue(AppInfo.Name, throwOnMissingValue: false);

        NotifyShell();
    }

    /// <summary>
    /// When registered but the exe has moved (or a new copy is running from elsewhere), point the
    /// registration at this exe so double-clicking a file keeps working. Never registers on its own.
    /// </summary>
    public static void RefreshIfMoved()
    {
        try
        {
            if (RegisteredExe() is { } registered &&
                !string.Equals(registered, ExePath, StringComparison.OrdinalIgnoreCase) &&
                !File.Exists(registered))
                Register();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            // Best effort; the user can re-register from Settings.
        }
    }

    /// <summary>Opens Settings → Default apps at CTSV Editor's page, where the user can make it the default.</summary>
    public static void OpenDefaultAppsSettings()
    {
        string uri = "ms-settings:defaultapps?registeredAppUser=" + Uri.EscapeDataString(AppInfo.Name);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri) { UseShellExecute = true });
    }

    private static void NotifyShell() => SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);

    private const int SHCNE_ASSOCCHANGED = 0x08000000;
    private const uint SHCNF_IDLIST = 0;

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);
}
