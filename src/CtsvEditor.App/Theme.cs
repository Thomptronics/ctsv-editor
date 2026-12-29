using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace CtsvEditor.App;

/// <summary>Resource keys for the app's own colors, which differ between light and dark themes.</summary>
public static class ThemeKeys
{
    public const string TitleRowBackground = "Ctsv.TitleRowBackground";
    public const string GridLine = "Ctsv.GridLine";
    public const string MutedText = "Ctsv.MutedText";
    public const string RowHeaderText = "Ctsv.RowHeaderText";
    public const string HeaderBackground = "Ctsv.HeaderBackground";
    public const string HeaderSelected = "Ctsv.HeaderSelected";
    public const string FrozenBackground = "Ctsv.FrozenBackground";
    public const string AlternateRow = "Ctsv.AlternateRow";
    public const string Accent = "Ctsv.Accent";
    public const string Warning = "Ctsv.Warning";
    public const string LoadingOverlay = "Ctsv.LoadingOverlay";
}

/// <summary>
/// Light/dark theme. Controls use WPF's Fluent theme (Windows 11 look), which can follow the Windows
/// "app mode" setting; the app's own colors (title row, grid lines…) are swapped to match.
/// </summary>
public static class ThemeManager
{
    private static ThemeChoice s_choice = ThemeChoice.System;
    private static bool s_listening;

    public static bool IsDark { get; private set; }

    /// <summary>A cell found by Find: amber with black text, which stands out in both themes.</summary>
    public static Brush MatchBackground { get; } = Brush("#FFFFC83D");
    public static Brush MatchForeground { get; } = Brush("#FF000000");

    /// <summary>Raised after the theme's resources change (a new choice, or Windows switching light/dark).</summary>
    public static event EventHandler? Changed;

    public static void Apply(ThemeChoice choice)
    {
        s_choice = choice;
#pragma warning disable WPF0001 // ThemeMode is marked experimental in .NET 9
        Application.Current.ThemeMode = choice switch
        {
            ThemeChoice.Light => ThemeMode.Light,
            ThemeChoice.Dark => ThemeMode.Dark,
            _ => ThemeMode.System,
        };
#pragma warning restore WPF0001
        if (!s_listening)
        {
            SystemEvents.UserPreferenceChanged += (_, e) =>
            {
                if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color && s_choice == ThemeChoice.System)
                    // Let WPF swap its own theme dictionaries first.
                    Application.Current.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, ApplyColors);
            };
            s_listening = true;
        }
        ApplyColors();
    }

    private static void ApplyColors()
    {
        IsDark = s_choice switch
        {
            ThemeChoice.Dark => true,
            ThemeChoice.Light => false,
            _ => WindowsUsesDarkApps(),
        };
        var r = Application.Current.Resources;
        r[ThemeKeys.TitleRowBackground] = Brush(IsDark ? "#FF2E2E2E" : "#FFF0F0F0");
        r[ThemeKeys.GridLine] = Brush(IsDark ? "#FF3C3C3C" : "#FFD8D8D8");
        r[ThemeKeys.MutedText] = Brush(IsDark ? "#FF9E9E9E" : "#FF6E6E6E");
        r[ThemeKeys.RowHeaderText] = Brush(IsDark ? "#FFA8A8A8" : "#FF606060");
        r[ThemeKeys.HeaderBackground] = Brush(IsDark ? "#FF262626" : "#FFF7F7F7");
        // Frozen title row and first column: a faint blue-grey tint so they read as "pinned".
        r[ThemeKeys.FrozenBackground] = Brush(IsDark ? "#FF263445" : "#FFE5EDF6");
        // Every other row: a faint wash over the grid's own background, so rows are easier to follow across.
        r[ThemeKeys.AlternateRow] = Brush(IsDark ? "#0DFFFFFF" : "#0A000000");
        r[ThemeKeys.HeaderSelected] = Brush(IsDark ? "#FF2F4A63" : "#FFCCE4F7");
        r[ThemeKeys.Accent] = Brush(IsDark ? "#FF4CA6FF" : "#FF0078D4");
        r[ThemeKeys.Warning] = Brush(IsDark ? "#FFFFB84D" : "#FFD08000");
        r[ThemeKeys.LoadingOverlay] = Brush(IsDark ? "#C0202020" : "#C0FFFFFF");

        // The Fluent theme's selected-cell colour is a bright cyan in dark mode; use a calmer, readable blue.
        r["DataGridRowSelectedBackgroundThemeBrush"] = Brush(IsDark ? "#FF264F78" : "#FFCCE4F7");
        r["DataGridRowSelectedForegroundThemeBrush"] = Brush(IsDark ? "#FFFFFFFF" : "#FF000000");
        Changed?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>
    /// A style based on one of the theme's named styles (or on nothing if the theme doesn't have it), with
    /// extra setters copied in. Used to make the Fluent grid compact; rebuild it when the theme changes.
    /// </summary>
    public static Style Derive(Type targetType, string themeKey, Style? extra, params SetterBase[] more)
    {
        var style = new Style(targetType, Application.Current.TryFindResource(themeKey) as Style);
        foreach (var setter in (extra?.Setters ?? []).Concat(more))
        {
            style.Setters.Add(setter switch
            {
                Setter s => new Setter(s.Property, s.Value),
                EventSetter e => new EventSetter(e.Event, e.Handler) { HandledEventsToo = e.HandledEventsToo },
                _ => setter,
            });
        }
        return style;
    }

    private static bool WindowsUsesDarkApps()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    private static SolidColorBrush Brush(string color)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        b.Freeze();
        return b;
    }
}
