using System.Globalization;
using System.IO;
using System.Windows.Data;

namespace WinFileOrganizer.App;

public sealed class DisplayPathConverter : IValueConverter
{
    private const string Alias = @"Демо\";
    public string? DemoRoot { private get; set; }
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string path) return string.Empty;
        if (DemoRoot is null) return path;
        var prefix = DemoRoot.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? Alias + path[prefix.Length..] : path;
    }
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string path) return string.Empty;
        return DemoRoot is not null && path.StartsWith(Alias, StringComparison.OrdinalIgnoreCase)
            ? Path.Combine(DemoRoot, path[Alias.Length..]) : path;
    }
}
