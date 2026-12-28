using IncidentHero.Agent.Tools.Formatting;

namespace IncidentHero.Agent.Tests;

public sealed class OutputBuilderTests
{
    [Fact]
    public void Rows_past_the_cap_are_cut_and_counted()
    {
        var output = new OutputBuilder("Q1 logs  {x}", cap: 500);
        for (var i = 0; i < 20; i++)
        {
            output.Row($"row {i:00} " + new string('x', 40));
        }

        var text = output.ToString();

        Assert.True(text.Length <= 500, $"{text.Length} characters");
        var shown = text.Split('\n').Count(line => line.StartsWith("row ", StringComparison.Ordinal));
        Assert.Contains($"{20 - shown} more rows cut to stay under the 500-character limit", text, StringComparison.Ordinal);
        Assert.Contains("row 00", text, StringComparison.Ordinal);
    }
}
