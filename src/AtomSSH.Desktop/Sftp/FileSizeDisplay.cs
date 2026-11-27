using System.Globalization;
using Avalonia.Data.Converters;

namespace AtomSSH.Desktop.Sftp;

public sealed class FileSizeDisplay : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        try
        {
            long? bytes = value switch { FileInfo file => file.Length, long length => length, _ => null };
            if (bytes is not >= 0) return "—";
            var size = (double)bytes.Value;
            var units = new[] { "B", "KiB", "MiB", "GiB", "TiB" };
            var unit = 0;
            while (size >= 1024 && unit < units.Length - 1) { size /= 1024; unit++; }
            return $"{size.ToString("0.#", culture)} {units[unit]}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return "—"; }
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
