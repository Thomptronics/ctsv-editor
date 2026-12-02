using System.Reflection;
using System.Runtime.InteropServices;

namespace CtsvEditor.App;

/// <summary>Name, version and copyright, read from the assembly attributes the project file sets.</summary>
public static class AppInfo
{
    public const string Name = "CTSV Editor";
    public const string RepositoryUrl = "https://github.com/Thomptronics/ctsv-editor";

    private static readonly Assembly Self = typeof(AppInfo).Assembly;

    /// <summary>Version as people read it, e.g. "1.0.0" (any "+commit" suffix the build adds is dropped).</summary>
    public static string Version { get; } = ShortVersion(
        Self.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? Self.GetName().Version?.ToString(3) ?? "0.0.0");

    /// <summary>Full informational version, including the commit the build came from when known.</summary>
    public static string BuildVersion { get; } =
        Self.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? Version;

    public static string Copyright { get; } =
        Self.GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright ?? "";

    public static string Runtime => RuntimeInformation.FrameworkDescription;

    private static string ShortVersion(string v) => v.Split('+')[0];
}
