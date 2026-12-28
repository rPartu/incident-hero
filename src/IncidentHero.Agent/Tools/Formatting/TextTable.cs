namespace IncidentHero.Agent.Tools.Formatting;

public static class TextTable
{
    // Pads the columns so they line up. Every row must have as many cells as the first.
    public static List<string> Align(List<string[]> rows)
    {
        var widths = rows[0].Select((_, column) => rows.Max(row => row[column].Length)).ToList();
        return [.. rows.Select(row => string.Join("  ", row.Select((cell, column) => cell.PadRight(widths[column]))).TrimEnd())];
    }
}
