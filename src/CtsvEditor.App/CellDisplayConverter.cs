using System.Globalization;
using System.Windows.Data;

namespace CtsvEditor.App;

/// <summary>
/// Rows have a fixed height, so a cell's line breaks are shown as a ⏎ symbol to keep its whole
/// text visible on one line. Display only: the cell's value is unchanged.
/// </summary>
public sealed class CellDisplayConverter : IValueConverter
{
    public static CellDisplayConverter Instance { get; } = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var text = value as string ?? "";
        return text.AsSpan().IndexOfAny('\r', '\n') < 0
            ? text
            : text.Replace("\r\n", " ⏎ ").Replace('\r', '\n').Replace("\n", " ⏎ ");
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Width for the row-number text so it can be right-aligned inside the row header.</summary>
public sealed class RowHeaderTextWidth : IValueConverter
{
    public static RowHeaderTextWidth Instance { get; } = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is double w && !double.IsNaN(w) ? Math.Max(0, w - 12) : double.NaN;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Visible when the bound string isn't empty (used for status bar separators).</summary>
public sealed class NonEmptyToVisibility : IValueConverter
{
    public static NonEmptyToVisibility Instance { get; } = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is string { Length: > 0 } ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
