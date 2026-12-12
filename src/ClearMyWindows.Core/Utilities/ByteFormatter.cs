using System.Globalization;

namespace ClearMyWindows.Core.Utilities;

public static class ByteFormatter
{
    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB", "PB"];

    public static string Format(long bytes, int decimals = 1)
    {
        if (bytes <= 0)
        {
            return "0 B";
        }

        double value = bytes;
        int unitIndex = 0;
        while (value >= 1024.0 && unitIndex < Units.Length - 1)
        {
            value /= 1024.0;
            unitIndex++;
        }

        if (unitIndex == 0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{bytes} B");
        }

        string format = decimals <= 0 ? "0" : $"0.{new string('#', decimals)}";
        if (decimals == 1 && unitIndex >= 2)
        {
            format = "0.0";
        }

        return $"{value.ToString(format, CultureInfo.InvariantCulture)} {Units[unitIndex]}";
    }

    public static (string Number, string Unit) SplitParts(long bytes)
    {
        string formatted = Format(bytes);
        int spaceIdx = formatted.IndexOf(' ');
        if (spaceIdx < 0)
        {
            return (formatted, "B");
        }

        return (formatted[..spaceIdx], formatted[(spaceIdx + 1)..]);
    }
}
